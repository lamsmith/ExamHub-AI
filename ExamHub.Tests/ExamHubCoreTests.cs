using ExamHub.Domain.Entities;
using ExamHub.Domain.Enums;
using ExamHub.Infrastructure.Persistence;
using ExamHub.Infrastructure.Services;
using ExamHub.Web.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ExamHub.Tests;

public class ExamHubCoreTests
{
    private static ApplicationDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new ApplicationDbContext(options);
    }

    [Fact]
    public async Task EvaluateAndSaveAsync_RejectsUnpublishedDraftExam()
    {
        await using var ctx = CreateDbContext();
        var draft = new Exam("Draft Exam", "Desc", ExamModuleType.General, 30, 60);
        draft.AddQuestion(new Question(draft.Id, QuestionType.ShortAnswer, "Q1", "Ans"));
        ctx.Exams.Add(draft);
        await ctx.SaveChangesAsync();

        var service = new ExamEvaluationService(ctx, new DevelopmentChatClient(), NullLogger<ExamEvaluationService>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.EvaluateAndSaveAsync("student-1", draft.Id, new Dictionary<Guid, string>()));
    }

    [Fact]
    public async Task EvaluateAndSaveAsync_SpeakingRecordingIsPendingReview_NotIncorrect()
    {
        await using var ctx = CreateDbContext();
        var exam = new Exam("Speaking Exam", "Desc", ExamModuleType.Speaking, 15, 60);
        var q = new Question(exam.Id, QuestionType.SpeakingPrompt, "Describe a book", "Rubric");
        exam.AddQuestion(q);
        exam.Publish();
        ctx.Exams.Add(exam);
        await ctx.SaveChangesAsync();

        var service = new ExamEvaluationService(ctx, new DevelopmentChatClient(), NullLogger<ExamEvaluationService>.Instance);

        var result = await service.EvaluateAndSaveAsync(
            "student-1",
            exam.Id,
            new Dictionary<Guid, string> { [q.Id] = "/Student/Exam/Audio?fileName=test.webm" });

        var answer = Assert.Single(result.UserAnswers);
        Assert.Null(answer.IsCorrect);
        Assert.Null(answer.ScoreObtained);
        Assert.Equal("Pending Manual Review", result.PredictedBandOrGrade);
        Assert.Equal("/Student/Exam/Audio?fileName=test.webm", answer.AudioFilePath);
    }

    [Fact]
    public async Task EvaluateAndSaveAsync_HandlesEmptyAnswersAndLargeExamsWithoutOverflow()
    {
        await using var ctx = CreateDbContext();
        var exam = new Exam("Large 120-Question Exam", "Desc", ExamModuleType.General, 120, 60);
        for (var i = 0; i < 120; i++)
        {
            exam.AddQuestion(new Question(exam.Id, QuestionType.ShortAnswer, $"Question {i + 1}", "yes"));
        }
        exam.Publish();
        ctx.Exams.Add(exam);
        await ctx.SaveChangesAsync();

        var service = new ExamEvaluationService(ctx, new DevelopmentChatClient(), NullLogger<ExamEvaluationService>.Instance);

        var result = await service.EvaluateAndSaveAsync("student-1", exam.Id, new Dictionary<Guid, string>());

        Assert.Equal(1200m, result.MaxScore);
        Assert.Equal(0m, result.TotalScore);
        Assert.Equal(120, result.UserAnswers.Count);
    }

    [Fact]
    public void ExamResult_RegradePreservesOriginalCompletedAtTimestamp()
    {
        var result = new ExamResult("student-1", Guid.NewGuid(), 10m);
        var originalTimestamp = result.CompletedAt;

        var answer = new UserAnswer(result.Id, Guid.NewGuid(), "answer");
        answer.SetGrading(true, 9m, "Good");
        result.AddUserAnswer(answer);

        Thread.Sleep(20);
        result.CalculateFinalScoreAndBand(updateCompletedAt: false);

        Assert.Equal(originalTimestamp, result.CompletedAt);
        Assert.Equal(9m, result.TotalScore);
        Assert.Equal("Band 9.0 (Expert)", result.PredictedBandOrGrade);
    }

    [Fact]
    public async Task SpacedRepetition_OnlyReviewsDueNonMasteredItems()
    {
        await using var ctx = CreateDbContext();
        var exam = new Exam("Reading", "Desc", ExamModuleType.Reading, 20, 60);
        var q = new Question(exam.Id, QuestionType.ShortAnswer, "Q1", "intermittency");
        exam.AddQuestion(q);
        ctx.Exams.Add(exam);
        await ctx.SaveChangesAsync();

        var sr = new SpacedRepetitionService(ctx);
        await sr.AddIncorrectAnswersAsync("student-1", exam.Id, new Dictionary<Guid, bool> { [q.Id] = false });

        // Newly added item is due in +1 day, so reviewing early must return false
        var reviewedEarly = await sr.ReviewItemAsync("student-1", q.Id, true);
        Assert.False(reviewedEarly);

        // Move NextReviewDate to past and verify review succeeds
        var item = await ctx.MistakeVaultItems.SingleAsync();
        ctx.Entry(item).Property(m => m.NextReviewDate).CurrentValue = DateTime.UtcNow.AddHours(-1);
        await ctx.SaveChangesAsync();

        var reviewedWhenDue = await sr.ReviewItemAsync("student-1", q.Id, true);
        Assert.True(reviewedWhenDue);
        Assert.True(item.IsMastered);
    }

    [Fact]
    public async Task AudioUploadValidator_RejectsHtmlPayloadRenamedToMp3()
    {
        var htmlBytes = System.Text.Encoding.UTF8.GetBytes("<html><script>alert(1)</script></html>");
        await using var ms = new MemoryStream(htmlBytes);
        IFormFile spoofedFile = new FormFile(ms, 0, htmlBytes.Length, "audio", "evil.mp3")
        {
            Headers = new HeaderDictionary(),
            ContentType = "audio/mpeg"
        };

        var (isValid, error, _, _) = await AudioUploadValidator.ValidateAsync(spoofedFile, 1024 * 1024, CancellationToken.None);

        Assert.False(isValid);
        Assert.Contains("audio header signature", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AudioUploadValidator_AcceptsValidWebmMagicBytes()
    {
        byte[] validWebmHeader = [0x1A, 0x45, 0xDF, 0xA3, 0x9F, 0x42, 0x86, 0x81, 0x01, 0x42, 0xF7, 0x81];
        await using var ms = new MemoryStream(validWebmHeader);
        IFormFile validFile = new FormFile(ms, 0, validWebmHeader.Length, "audio", "recording.webm")
        {
            Headers = new HeaderDictionary(),
            ContentType = "audio/webm"
        };

        var (isValid, error, ext, mime) = await AudioUploadValidator.ValidateAsync(validFile, 1024 * 1024, CancellationToken.None);

        Assert.True(isValid);
        Assert.Null(error);
        Assert.Equal(".webm", ext);
        Assert.Equal("audio/webm", mime);
    }
}
