using System.Collections.Generic;
using System.Threading.Tasks;

namespace ExamHub.Infrastructure.Services;

public class GeneratedQuestionDto
{
    public string PromptText { get; set; } = string.Empty;
    public string QuestionType { get; set; } = "MultipleChoice";
    public string? OptionsJson { get; set; }
    public string CorrectAnswer { get; set; } = string.Empty;
    public string? Explanation { get; set; }
}

public interface IAiQuestionGeneratorService
{
    Task<List<GeneratedQuestionDto>> GenerateQuestionsFromTextAsync(string pageText, int pageNumber);
}
