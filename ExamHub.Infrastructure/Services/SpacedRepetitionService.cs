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
    Task ReviewItemAsync(string userId, Guid questionId, bool isCorrect);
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
        var incorrectQuestions = questionResults
            .Where(r => !r.Value)
            .Select(r => r.Key);

        foreach (var questionId in incorrectQuestions)
        {
            var existing = await _context.MistakeVaultItems
                .FirstOrDefaultAsync(m => m.UserId == userId && m.QuestionId == questionId);

            if (existing != null)
            {
                existing.RecordIncorrectAttempt();
            }
            else
            {
                var item = new MistakeVaultItem(userId, questionId);
                _context.MistakeVaultItems.Add(item);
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

    public async Task ReviewItemAsync(string userId, Guid questionId, bool isCorrect)
    {
        var item = await _context.MistakeVaultItems
            .FirstOrDefaultAsync(m => m.UserId == userId && m.QuestionId == questionId);

        if (item == null) return;

        if (isCorrect)
        {
            item.RecordCorrectAttempt();
        }
        else
        {
            item.RecordIncorrectAttempt();
        }

        await _context.SaveChangesAsync();
    }
}
