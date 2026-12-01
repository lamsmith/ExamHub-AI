using System;
using System.Collections.Generic;

namespace ExamHub.Domain.Entities;

public class Passage
{
    public Guid Id { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string ContentMarkdown { get; private set; } = string.Empty;

    public ICollection<Question> Questions { get; private set; } = new List<Question>();

    private Passage() { }

    public Passage(string title, string contentMarkdown)
    {
        Id = Guid.NewGuid();
        Title = title ?? throw new ArgumentNullException(nameof(title));
        ContentMarkdown = contentMarkdown ?? throw new ArgumentNullException(nameof(contentMarkdown));
    }

    public void UpdateContent(string title, string contentMarkdown)
    {
        Title = title ?? throw new ArgumentNullException(nameof(title));
        ContentMarkdown = contentMarkdown ?? throw new ArgumentNullException(nameof(contentMarkdown));
    }
}
