using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace ExamHub.Infrastructure.Services;

public class AiQuestionGeneratorService : IAiQuestionGeneratorService
{
    private readonly IChatClient _chatClient;
    private readonly ILogger<AiQuestionGeneratorService> _logger;

    private const string SystemPrompt = """
        You are an expert exam question generator. Given a text passage from an academic document, 
        generate multiple-choice, true/false, and short-answer questions that test comprehension.
        
        Return a JSON array of question objects with these fields:
        - PromptText: The question text
        - QuestionType: One of "MultipleChoice", "TrueFalseNotGiven", "ShortAnswer", "Essay", "SpeakingPrompt"
        - OptionsJson: For multiple choice, a JSON array of options like ["A", "B", "C", "D"]. For others, null.
        - CorrectAnswer: The correct answer text
        - Explanation: Brief explanation of why this is correct
        
        Generate exactly 3 questions per page. Return ONLY valid JSON, no markdown or extra text.
        """;

    public AiQuestionGeneratorService(IChatClient chatClient, ILogger<AiQuestionGeneratorService> logger)
    {
        _chatClient = chatClient ?? throw new ArgumentNullException(nameof(chatClient));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<List<GeneratedQuestionDto>> GenerateQuestionsFromTextAsync(string pageText, int pageNumber)
    {
        if (string.IsNullOrWhiteSpace(pageText))
        {
            _logger.LogWarning("Empty page text provided for page {PageNumber}", pageNumber);
            return new List<GeneratedQuestionDto>();
        }

        try
        {
            var userMessage = $"Page {pageNumber} text:\n\n{pageText}";

            var prompt = $"{SystemPrompt}\n\n{userMessage}";

            var options = new ChatOptions
            {
                Temperature = 0.3f,
                MaxOutputTokens = 2000
            };

            var response = await _chatClient.CompleteAsync(prompt, options);

            var responseText = response.Message?.Text?.Trim() ?? "[]";

            // Strip markdown code fences if present
            if (responseText.StartsWith("```"))
            {
                responseText = responseText.Trim('`', ' ', '\n', '\r');
                if (responseText.StartsWith("json"))
                    responseText = responseText.Substring(4).Trim();
            }

            var questions = JsonSerializer.Deserialize<List<GeneratedQuestionDto>>(responseText, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            return questions ?? new List<GeneratedQuestionDto>();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to generate questions for page {PageNumber}", pageNumber);
            return new List<GeneratedQuestionDto>();
        }
    }
}
