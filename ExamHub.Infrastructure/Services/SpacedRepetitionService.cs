using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ExamHub.Domain.Entities;
using ExamHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ExamHub.Infrastructure.Services;

public interface ISpacedRepetitionService
{
    Task AddIncorrectAnswersAsync(string userId, Guid examId, Dictionary<Guid, bool> questionResults);
    Task<List<MistakeVaultItem>> GetOverdueItemsAsync(string userId);
    Task<List<MistakeVaultItem>> GetAllUserItemsAsync(string userId);
    Task<bool> ReviewItemAsync(string userId, Guid questionId, bool isCorrect);
}

public class SpacedRepetitionService : ISpacedRepetitionService
{
    private readonly ApplicationDbContext _context;

    public SpacedRepetitionService(ApplicationDbContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public async Task AddIncorrectAnswersAsync(string userId, Guid examId, Dictionary<Guid, bool> questionResults)
    {
        var incorrectQuestionIds = questionResults
            .Where(r => !r.Value)
            .Select(r => r.Key)
            .Distinct()
            .ToList();

        if (incorrectQuestionIds.Count == 0)
        {
            return;
        }

        // Single batch lookup instead of N+1 queries
        var existingByQuestionId = await _context.MistakeVaultItems
            .Where(m => m.UserId == userId && incorrectQuestionIds.Contains(m.QuestionId))
            .ToDictionaryAsync(m => m.QuestionId);

        foreach (var questionId in incorrectQuestionIds)
        {
            if (existingByQuestionId.TryGetValue(questionId, out var existing))
            {
                existing.RecordIncorrectAttempt();
            }
            else
            {
                _context.MistakeVaultItems.Add(new MistakeVaultItem(userId, questionId));
            }
        }

        await _context.SaveChangesAsync();
    }

    public async Task<List<MistakeVaultItem>> GetOverdueItemsAsync(string userId)
    {
        return await _context.MistakeVaultItems
            .Where(m => m.UserId == userId
                && !m.IsMastered
                && m.NextReviewDate <= DateTime.UtcNow)
            .Include(m => m.Question)
            .OrderBy(m => m.NextReviewDate)
            .ToListAsync();
    }

    public async Task<List<MistakeVaultItem>> GetAllUserItemsAsync(string userId)
    {
        return await _context.MistakeVaultItems
            .Where(m => m.UserId == userId)
            .Include(m => m.Question)
            .OrderBy(m => m.IsMastered)
            .ThenBy(m => m.NextReviewDate)
            .ToListAsync();
    }

    public async Task<bool> ReviewItemAsync(string userId, Guid questionId, bool isCorrect)
    {
        var now = DateTime.UtcNow;
        var item = await _context.MistakeVaultItems
            .FirstOrDefaultAsync(m => m.UserId == userId
                && m.QuestionId == questionId
                && !m.IsMastered
                && m.NextReviewDate <= now);

        if (item == null) return false;

        if (isCorrect)
        {
            item.RecordCorrectAttempt();
        }
        else
        {
            item.RecordIncorrectAttempt();
        }

        await _context.SaveChangesAsync();
        return true;
    }
}
