using System;
using System.Collections.Generic;
using ExamHub.Domain.Enums;

namespace ExamHub.Domain.Entities;

public class Question
{
    public Guid Id { get; private set; }
    public Guid ExamId { get; private set; }
    public Guid? PassageId { get; private set; }
    public QuestionType Type { get; private set; }
    public string PromptText { get; private set; } = string.Empty;
    public string? OptionsJson { get; private set; }
    public string CorrectAnswer { get; private set; } = string.Empty;
    public string? Explanation { get; private set; }
    public int? SourcePageNumber { get; private set; }
    public string? SourceSnippet { get; private set; }

    public Exam Exam { get; private set; } = null!;
    public Passage? Passage { get; private set; }
    public ICollection<UserAnswer> UserAnswers { get; private set; } = new List<UserAnswer>();

    private Question() { }

    public Question(
        Guid examId,
        QuestionType type,
        string promptText,
        string correctAnswer,
        Guid? passageId = null,
        string? optionsJson = null,
        string? explanation = null,
        int? sourcePageNumber = null,
        string? sourceSnippet = null)
    {
        Id = Guid.NewGuid();
        ExamId = examId;
        Type = type;
        PromptText = promptText ?? throw new ArgumentNullException(nameof(promptText));
        CorrectAnswer = correctAnswer ?? string.Empty;
        PassageId = passageId;
        OptionsJson = optionsJson;
        Explanation = explanation;
        SourcePageNumber = sourcePageNumber;
        SourceSnippet = sourceSnippet;
    }

    public void UpdateQuestionDetails(
        string promptText,
        string? optionsJson,
        string correctAnswer,
        string? explanation)
    {
        PromptText = promptText ?? throw new ArgumentNullException(nameof(promptText));
        OptionsJson = optionsJson;
        CorrectAnswer = correctAnswer ?? string.Empty;
        Explanation = explanation;
    }

    public void AssignPassage(Guid passageId)
    {
        PassageId = passageId;
    }
}
