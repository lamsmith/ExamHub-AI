using System;

namespace ExamHub.Domain.Entities;

public class MistakeVaultItem
{
    public Guid Id { get; private set; }
    public string UserId { get; private set; } = string.Empty;
    public Guid QuestionId { get; private set; }
    public int IncorrectCount { get; private set; }
    public DateTime NextReviewDate { get; private set; }
    public bool IsMastered { get; private set; }

    public Question Question { get; private set; } = null!;

    private MistakeVaultItem() { }

    public MistakeVaultItem(string userId, Guid questionId)
    {
        Id = Guid.NewGuid();
        UserId = userId ?? throw new ArgumentNullException(nameof(userId));
        QuestionId = questionId;
        IncorrectCount = 1;
        NextReviewDate = DateTime.UtcNow.AddDays(1);
        IsMastered = false;
    }

    public void RecordIncorrectAttempt()
    {
        IncorrectCount++;
        NextReviewDate = DateTime.UtcNow.AddDays(1);
        IsMastered = false;
    }

    public void RecordCorrectAttempt()
    {
        // Spaced repetition progression: 1 day -> 3 days -> 7 days -> Mastered
        if (NextReviewDate <= DateTime.UtcNow)
        {
            if (IncorrectCount > 1)
            {
                IncorrectCount--;
                NextReviewDate = DateTime.UtcNow.AddDays(3);
            }
            else
            {
                IsMastered = true;
                NextReviewDate = DateTime.UtcNow.AddDays(30);
            }
        }
        else
        {
            NextReviewDate = DateTime.UtcNow.AddDays(7);
        }
    }

    public void MarkAsMastered()
    {
        IsMastered = true;
    }
}
