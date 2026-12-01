using ExamHub.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExamHub.Infrastructure.Persistence.Configurations;

public class UserAnswerConfiguration : IEntityTypeConfiguration<UserAnswer>
{
    public void Configure(EntityTypeBuilder<UserAnswer> builder)
    {
        builder.ToTable("UserAnswers");

        builder.HasKey(ua => ua.Id);

        builder.Property(ua => ua.SubmittedAnswerText)
            .HasMaxLength(4000);

        builder.Property(ua => ua.AudioFilePath)
            .HasMaxLength(500);

        builder.Property(ua => ua.ScoreObtained)
            .HasPrecision(5, 2);

        builder.HasIndex(ua => ua.ExamResultId)
            .HasDatabaseName("IX_UserAnswers_ExamResultId");
    }
}
