using System;
using System.Threading.Tasks;
using ExamHub.Domain.Entities;

namespace ExamHub.Infrastructure.Services;

public interface IExamEvaluationService
{
    Task<ExamResult> EvaluateAndSaveAsync(string userId, Guid examId, Dictionary<Guid, string> answers);
}
