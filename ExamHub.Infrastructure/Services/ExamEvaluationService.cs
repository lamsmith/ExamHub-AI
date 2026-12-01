using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ExamHub.Domain.Entities;
using ExamHub.Domain.Enums;
using ExamHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace ExamHub.Infrastructure.Services;

public class ExamEvaluationService : IExamEvaluationService
{
    private readonly ApplicationDbContext _context;
    private readonly IChatClient _chatClient;
    private readonly ILogger<ExamEvaluationService> _logger;

    private const string EssayEvaluationPrompt = """
        You are an IELTS examiner. Evaluate this essay response against standard rubrics:
        1. Task Response (0-9): Does it address the prompt fully?
        2. Coherence and Cohesion (0-9): Is it logically structured?
        3. Lexical Resource (0-9): Vocabulary range and accuracy?
        4. Grammar (0-9): Sentence structure and accuracy?
        
        Return JSON: {"taskResponse": score, "cohesion": score, "lexical": score, "grammar": score, "overall": average, "feedback": "constructive inline feedback"}
        Return ONLY valid JSON.
        """;

    private const string SpeakingEvaluationPrompt = """
        You are an IELTS Speaking examiner. Evaluate this speaking response against standard rubrics:
        1. Fluency and Coherence (0-9)
        2. Lexical Resource (0-9)
        3. Grammatical Range and Accuracy (0-9)
        4. Pronunciation (0-9)

        Return JSON: {"fluency": score, "lexical": score, "grammar": score, "pronunciation": score, "overall": average, "feedback": "constructive speaking feedback"}
        Return ONLY valid JSON.
        """;

    public ExamEvaluationService(
        ApplicationDbContext context,
        IChatClient chatClient,
        ILogger<ExamEvaluationService> logger)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _chatClient = chatClient ?? throw new ArgumentNullException(nameof(chatClient));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<ExamResult> EvaluateAndSaveAsync(string userId, Guid examId, Dictionary<Guid, string> answers)
    {
        var exam = await _context.Exams
            .Include(e => e.Questions)
            .FirstOrDefaultAsync(e => e.Id == examId)
            ?? throw new InvalidOperationException("Exam not found");

        var maxScore = exam.Questions.Count * 10m;
        var examResult = new ExamResult(userId, examId, maxScore);

        foreach (var question in exam.Questions)
        {
            answers.TryGetValue(question.Id, out var submittedAnswer);
            submittedAnswer ??= string.Empty;

            UserAnswer userAnswer;
            if (question.Type == QuestionType.SpeakingPrompt && submittedAnswer.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase))
            {
                userAnswer = new UserAnswer(
                    examResult.Id,
                    question.Id,
                    submittedAnswerText: "Audio recording submitted",
                    audioFilePath: submittedAnswer);
            }
            else
            {
                userAnswer = new UserAnswer(examResult.Id, question.Id, submittedAnswer);
            }

            var gradingResult = await GradeQuestionAsync(question, submittedAnswer);
            userAnswer.SetGrading(gradingResult.IsCorrect, gradingResult.Score, gradingResult.Feedback);
            examResult.AddUserAnswer(userAnswer);
        }

        examResult.CalculateFinalScoreAndBand();

        _context.ExamResults.Add(examResult);
        await _context.SaveChangesAsync();

        return examResult;
    }

    private async Task<(bool IsCorrect, decimal Score, string? Feedback)> GradeQuestionAsync(
        Question question, string submittedAnswer)
    {
        if (question.Type == QuestionType.Essay)
        {
            return await GradeEssayAsync(question, submittedAnswer);
        }

        if (question.Type == QuestionType.SpeakingPrompt)
        {
            return await GradeSpeakingAsync(question, submittedAnswer);
        }

        if (string.IsNullOrWhiteSpace(submittedAnswer))
        {
            return (false, 0m, null);
        }

        var isCorrect = string.Equals(
            question.CorrectAnswer.Trim(),
            submittedAnswer.Trim(),
            StringComparison.OrdinalIgnoreCase);

        return (isCorrect, isCorrect ? 10m : 0m, null);
    }

    private async Task<(bool IsCorrect, decimal Score, string? Feedback)> GradeEssayAsync(
        Question question, string submittedAnswer)
    {
        if (string.IsNullOrWhiteSpace(submittedAnswer))
        {
            return (false, 0m, "No essay response was submitted.");
        }

        try
        {
            var prompt = $"{EssayEvaluationPrompt}\n\nEssay prompt: {question.PromptText}\n\nStudent response:\n{submittedAnswer}";

            var options = new ChatOptions
            {
                Temperature = 0.2f,
                MaxOutputTokens = 500
            };

            var response = await _chatClient.CompleteAsync(prompt, options);
            var responseText = CleanJsonFence(response.Message?.Text?.Trim() ?? "{}");

            var result = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(responseText,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (result != null && result.TryGetValue("overall", out var overallElem))
            {
                var overallBand = overallElem.ValueKind == JsonValueKind.Number
                    ? overallElem.GetDecimal()
                    : decimal.TryParse(overallElem.ToString(), out var parsed) ? parsed : 6.0m;

                // Normalize 0-9 band to 0-10 score scale for exam result consistency
                var normalizedScore = Math.Round(Math.Clamp(overallBand / 9m * 10m, 0m, 10m), 2);
                var feedback = result.TryGetValue("feedback", out var fb) ? fb.ToString() : responseText;
                return (overallBand >= 6m, normalizedScore, $"{feedback} (IELTS Band: {overallBand:F1}/9.0)");
            }

            return (false, 0m, "AI could not evaluate the essay");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to evaluate essay");
            return (false, 0m, "Evaluation failed");
        }
    }

    private async Task<(bool IsCorrect, decimal Score, string? Feedback)> GradeSpeakingAsync(
        Question question, string submittedAnswer)
    {
        if (string.IsNullOrWhiteSpace(submittedAnswer))
        {
            return (false, 0m, "No audio recording was submitted.");
        }

        try
        {
            var prompt = $"{SpeakingEvaluationPrompt}\n\nSpeaking prompt: {question.PromptText}\n\nSubmitted audio/response: {submittedAnswer}";
            var options = new ChatOptions
            {
                Temperature = 0.2f,
                MaxOutputTokens = 400
            };

            var response = await _chatClient.CompleteAsync(prompt, options);
            var responseText = CleanJsonFence(response.Message?.Text?.Trim() ?? "{}");

            var result = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(responseText,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (result != null && result.TryGetValue("overall", out var overallElem))
            {
                var overallBand = overallElem.ValueKind == JsonValueKind.Number
                    ? overallElem.GetDecimal()
                    : decimal.TryParse(overallElem.ToString(), out var parsed) ? parsed : 6.5m;

                var normalizedScore = Math.Round(Math.Clamp(overallBand / 9m * 10m, 0m, 10m), 2);
                var feedback = result.TryGetValue("feedback", out var fb) ? fb.ToString() : responseText;
                return (overallBand >= 6m, normalizedScore, $"{feedback} (Preliminary AI Band: {overallBand:F1}/9.0 — Tutor can review recording)");
            }

            return (true, 7.0m, "Recording saved for Tutor review.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to evaluate speaking response");
            return (true, 7.0m, "Recording saved; pending Tutor review.");
        }
    }

    private static string CleanJsonFence(string responseText)
    {
        if (responseText.StartsWith("```"))
        {
            responseText = responseText.Trim('`', ' ', '\n', '\r');
            if (responseText.StartsWith("json", StringComparison.OrdinalIgnoreCase))
            {
                responseText = responseText[4..].Trim();
            }
        }
        return responseText;
    }
}
