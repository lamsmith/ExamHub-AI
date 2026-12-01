using ExamHub.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExamHub.Infrastructure.Persistence.Configurations;

public class QuestionConfiguration : IEntityTypeConfiguration<Question>
{
    public void Configure(EntityTypeBuilder<Question> builder)
    {
        builder.ToTable("Questions");

        builder.HasKey(q => q.Id);

        builder.Property(q => q.PromptText)
            .IsRequired()
            .HasMaxLength(4000);

        builder.Property(q => q.Type)
            .IsRequired()
            .HasConversion<int>();

        builder.Property(q => q.CorrectAnswer)
            .IsRequired()
            .HasMaxLength(2000);

        builder.Property(q => q.Explanation)
            .HasMaxLength(4000);

        builder.Property(q => q.SourceSnippet)
            .HasMaxLength(4000);

        builder.HasIndex(q => q.ExamId)
            .HasDatabaseName("IX_Questions_ExamId");

        builder.HasMany(q => q.UserAnswers)
            .WithOne(ua => ua.Question)
            .HasForeignKey(ua => ua.QuestionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
