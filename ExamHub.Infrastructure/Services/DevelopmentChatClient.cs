using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace ExamHub.Infrastructure.Services;

public class DevelopmentChatClient : IChatClient
{
    public ChatClientMetadata Metadata => new("development", new Uri("https://localhost:5001/dev"));

    public void Dispose()
    {
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        return null;
    }

    public Task<ChatCompletion> CompleteAsync(
        IList<ChatMessage> chatMessages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var combinedPrompt = string.Join("\n", chatMessages.Select(m => m.Text ?? string.Empty));
        var responseText = GenerateMockResponse(combinedPrompt);

        return Task.FromResult(new ChatCompletion(new ChatMessage(ChatRole.Assistant, responseText)));
    }

    public IAsyncEnumerable<StreamingChatCompletionUpdate> CompleteStreamingAsync(
        IList<ChatMessage> chatMessages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        throw new NotImplementedException("Streaming not supported in development client.");
    }

    private static string GenerateMockResponse(string prompt)
    {
        if (prompt.Contains("Evaluate this essay", StringComparison.OrdinalIgnoreCase) ||
            prompt.Contains("IELTS examiner", StringComparison.OrdinalIgnoreCase))
        {
            return """
            {
                "taskResponse": 7,
                "cohesion": 6.5,
                "lexical": 7,
                "grammar": 6.5,
                "overall": 6.5,
                "feedback": "The response addresses the prompt well with clear organization. To achieve a higher band, incorporate more precise academic vocabulary and varied complex sentence structures."
            }
            """;
        }

        if (prompt.Contains("Speaking examiner", StringComparison.OrdinalIgnoreCase) ||
            prompt.Contains("speaking response", StringComparison.OrdinalIgnoreCase))
        {
            return """
            {
                "fluency": 7,
                "lexical": 6.5,
                "grammar": 7,
                "pronunciation": 7,
                "overall": 7.0,
                "feedback": "Audio recording received and analyzed. Good pacing and natural discourse markers; focus on expanding idiomatic expressions."
            }
            """;
        }

        if (prompt.Contains("exam question", StringComparison.OrdinalIgnoreCase) ||
            prompt.Contains("Generate", StringComparison.OrdinalIgnoreCase) ||
            prompt.Contains("Page ", StringComparison.OrdinalIgnoreCase))
        {
            return BuildQuestionsFromPageText(prompt);
        }

        return "[]";
    }

    private static string BuildQuestionsFromPageText(string prompt)
    {
        // Extract the page text portion after "Page N text:" if present
        var pageHeaderMatch = Regex.Match(prompt, @"Page\s+(\d+)\s+text:\s*", RegexOptions.IgnoreCase);
        var rawPageText = pageHeaderMatch.Success
            ? prompt[(pageHeaderMatch.Index + pageHeaderMatch.Length)..].Trim()
            : prompt.Trim();

        var pageLabel = pageHeaderMatch.Success ? $"Page {pageHeaderMatch.Groups[1].Value}" : "the passage";

        // Split into clean sentences
        var sentences = Regex.Split(rawPageText, @"(?<=[.!?])\s+|\r?\n")
            .Select(s => Regex.Replace(s.Trim(), @"\s+", " "))
            .Where(s => s.Length >= 25 && s.Length <= 220)
            .Distinct()
            .ToList();

        var primaryFact = sentences.FirstOrDefault()
            ?? (rawPageText.Length > 140 ? rawPageText[..140].Trim() : rawPageText);
        if (string.IsNullOrWhiteSpace(primaryFact))
        {
            primaryFact = "The document introduces the core principles and concepts of the subject.";
        }

        var secondaryFact = sentences.Skip(1).FirstOrDefault() ?? primaryFact;

        // Extract a meaningful keyword (5+ letters) from the text for the short-answer question
        var words = Regex.Matches(secondaryFact, @"\b[A-Za-z]{5,15}\b")
            .Select(m => m.Value)
            .Where(w => !IsCommonStopWord(w))
            .ToList();

        var keyTerm = words.FirstOrDefault() ?? "concept";
        var maskedSentence = Regex.Replace(
            secondaryFact,
            $@"\b{Regex.Escape(keyTerm)}\b",
            "________",
            RegexOptions.IgnoreCase);

        var mcOptions = new List<string>
        {
            primaryFact.Length > 110 ? primaryFact[..110] + "..." : primaryFact,
            "The passage argues that the topic has no practical relevance in modern contexts.",
            "None of the concepts mentioned in the section can be measured or evaluated.",
            "The author concludes that traditional methods should be completely abandoned."
        };

        var questions = new List<GeneratedQuestionDto>
        {
            new()
            {
                PromptText = $"According to {pageLabel}, which of the following statements is directly supported by the text?",
                QuestionType = "MultipleChoice",
                OptionsJson = JsonSerializer.Serialize(mcOptions),
                CorrectAnswer = mcOptions[0],
                Explanation = $"Directly stated on {pageLabel}: \"{primaryFact}\""
            },
            new()
            {
                PromptText = $"True, False, or Not Given: According to {pageLabel}, \"{secondaryFact}\"",
                QuestionType = "TrueFalseNotGiven",
                OptionsJson = null,
                CorrectAnswer = "True",
                Explanation = $"This statement appears verbatim in the source text on {pageLabel}."
            },
            new()
            {
                PromptText = $"Fill in the missing term from {pageLabel}: \"{maskedSentence}\"",
                QuestionType = "ShortAnswer",
                OptionsJson = null,
                CorrectAnswer = keyTerm,
                Explanation = $"The complete sentence on {pageLabel} reads: \"{secondaryFact}\""
            }
        };

        return JsonSerializer.Serialize(questions);
    }

    private static bool IsCommonStopWord(string word)
    {
        string[] stopWords =
        [
            "which", "their", "there", "these", "those", "where", "while", "would",
            "could", "should", "about", "after", "before", "between", "through",
            "during", "under", "above", "below", "other", "every", "first", "second"
        ];
        return stopWords.Contains(word.ToLowerInvariant());
    }
}
