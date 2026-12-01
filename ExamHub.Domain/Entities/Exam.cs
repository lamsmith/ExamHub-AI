using System;
using System.Collections.Generic;

using ExamHub.Domain.Enums;

namespace ExamHub.Domain.Entities;

public class Exam
{
    public Guid Id { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public ExamModuleType ModuleType { get; private set; }
    public int DurationMinutes { get; private set; }
    public double PassPercentage { get; private set; }
    public bool IsPublished { get; private set; }
    public string? AudioFilePath { get; private set; }
    public DateTime CreatedAt { get; private set; }

    public ICollection<Question> Questions { get; private set; } = new List<Question>();
    public ICollection<ExamResult> ExamResults { get; private set; } = new List<ExamResult>();

    private Exam() { }

    public Exam(
        string title,
        string description,
        ExamModuleType moduleType,
        int durationMinutes,
        double passPercentage,
        string? audioFilePath = null)
    {
        Id = Guid.NewGuid();
        Title = title ?? throw new ArgumentNullException(nameof(title));
        Description = description ?? string.Empty;
        ModuleType = moduleType;
        DurationMinutes = durationMinutes > 0 ? durationMinutes : 30;
        PassPercentage = passPercentage >= 0 ? passPercentage : 60.0;
        AudioFilePath = audioFilePath;
        IsPublished = false;
        CreatedAt = DateTime.UtcNow;
    }

    public void Publish()
    {
        IsPublished = true;
    }

    public void Unpublish()
    {
        IsPublished = false;
    }

    public void SetAudioFilePath(string? audioFilePath)
    {
        AudioFilePath = audioFilePath;
    }

    public void UpdateDetails(
        string title,
        string description,
        ExamModuleType moduleType,
        int durationMinutes,
        double passPercentage)
    {
        Title = title ?? throw new ArgumentNullException(nameof(title));
        Description = description ?? string.Empty;
        ModuleType = moduleType;
        DurationMinutes = durationMinutes > 0 ? durationMinutes : 30;
        PassPercentage = passPercentage >= 0 ? passPercentage : 60.0;
    }

    public void AddQuestion(Question question)
    {
        if (question == null) throw new ArgumentNullException(nameof(question));
        Questions.Add(question);
    }
}
