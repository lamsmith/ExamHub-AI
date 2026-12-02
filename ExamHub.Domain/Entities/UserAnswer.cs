using System;

namespace ExamHub.Domain.Entities;

public class UserAnswer
{
    public Guid Id { get; private set; }
    public Guid ExamResultId { get; private set; }
    public Guid QuestionId { get; private set; }
    public string? SubmittedAnswerText { get; private set; }
    public string? AudioFilePath { get; private set; }
    public bool? IsCorrect { get; private set; }
    public decimal? ScoreObtained { get; private set; }
    public string? AiFeedbackJson { get; private set; }

    public ExamResult ExamResult { get; private set; } = null!;
    public Question Question { get; private set; } = null!;

    private UserAnswer() { }

    public UserAnswer(Guid examResultId, Guid questionId, string? submittedAnswerText = null, string? audioFilePath = null)
    {
        Id = Guid.NewGuid();
        ExamResultId = examResultId;
        QuestionId = questionId;
        SubmittedAnswerText = submittedAnswerText;
        AudioFilePath = audioFilePath;
    }

    public void UpdateAnswerText(string submittedAnswerText)
    {
        SubmittedAnswerText = submittedAnswerText;
    }

    public void SetAudioPath(string audioFilePath)
    {
        AudioFilePath = audioFilePath ?? throw new ArgumentNullException(nameof(audioFilePath));
    }

    public void SetGrading(bool isCorrect, decimal scoreObtained, string? aiFeedbackJson = null)
    {
        IsCorrect = isCorrect;
        ScoreObtained = scoreObtained;
        AiFeedbackJson = aiFeedbackJson;
    }

    public void SetPendingReview(string? feedback = null)
    {
        IsCorrect = null;
        ScoreObtained = null;
        AiFeedbackJson = feedback;
    }
}
