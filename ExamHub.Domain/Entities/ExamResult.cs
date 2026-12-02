using System;
using System.Collections.Generic;
using System.Linq;

namespace ExamHub.Domain.Entities;

public class ExamResult
{
    public Guid Id { get; private set; }
    public string UserId { get; private set; } = string.Empty;
    public Guid ExamId { get; private set; }
    public decimal TotalScore { get; private set; }
    public decimal MaxScore { get; private set; }
    public string? PredictedBandOrGrade { get; private set; }
    public DateTime CompletedAt { get; private set; }

    public Exam Exam { get; private set; } = null!;
    public ICollection<UserAnswer> UserAnswers { get; private set; } = new List<UserAnswer>();

    private ExamResult() { }

    public ExamResult(string userId, Guid examId, decimal maxScore)
    {
        Id = Guid.NewGuid();
        UserId = userId ?? throw new ArgumentNullException(nameof(userId));
        ExamId = examId;
        MaxScore = maxScore;
        TotalScore = 0;
        CompletedAt = DateTime.UtcNow;
    }

    public void AddUserAnswer(UserAnswer userAnswer)
    {
        UserAnswers.Add(userAnswer);
    }

    public void CalculateFinalScoreAndBand(bool updateCompletedAt = true)
    {
        TotalScore = UserAnswers.Sum(a => a.ScoreObtained ?? 0m);
        if (updateCompletedAt)
        {
            CompletedAt = DateTime.UtcNow;
        }

        if (MaxScore <= 0)
        {
            PredictedBandOrGrade = "Band 0.0";
            return;
        }

        var gradedCount = UserAnswers.Count(a => a.IsCorrect.HasValue);
        var pendingCount = UserAnswers.Count(a => !a.IsCorrect.HasValue);

        if (gradedCount == 0 && pendingCount > 0)
        {
            PredictedBandOrGrade = "Pending Manual Review";
            return;
        }

        var effectiveMax = pendingCount > 0 ? gradedCount * 10m : MaxScore;
        var percentage = effectiveMax > 0 ? (double)(TotalScore / effectiveMax) * 100.0 : 0.0;
        var band = percentage switch
        {
            >= 90 => "Band 9.0 (Expert)",
            >= 80 => "Band 8.0 (Very Good)",
            >= 70 => "Band 7.0 (Good)",
            >= 60 => "Band 6.0 (Competent)",
            >= 50 => "Band 5.0 (Modest)",
            >= 40 => "Band 4.0 (Limited)",
            _ => "Band 3.0 (Extremely Limited)"
        };

        PredictedBandOrGrade = pendingCount > 0 ? $"{band} (Partial — {pendingCount} pending review)" : band;
    }
}
