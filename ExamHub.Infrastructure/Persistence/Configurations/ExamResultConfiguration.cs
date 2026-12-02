using ExamHub.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExamHub.Infrastructure.Persistence.Configurations;

public class ExamResultConfiguration : IEntityTypeConfiguration<ExamResult>
{
    public void Configure(EntityTypeBuilder<ExamResult> builder)
    {
        builder.ToTable("ExamResults");

        builder.HasKey(er => er.Id);

        builder.Property(er => er.UserId)
            .IsRequired()
            .HasMaxLength(450);

        builder.Property(er => er.TotalScore)
            .HasPrecision(10, 2)
            .IsRequired();

        builder.Property(er => er.MaxScore)
            .HasPrecision(10, 2)
            .IsRequired();

        builder.Property(er => er.PredictedBandOrGrade)
            .HasMaxLength(100);

        builder.Property(er => er.CompletedAt)
            .IsRequired();

        builder.HasIndex(er => er.UserId)
            .HasDatabaseName("IX_ExamResults_UserId");

        builder.HasIndex(er => er.ExamId)
            .HasDatabaseName("IX_ExamResults_ExamId");

        builder.HasMany(er => er.UserAnswers)
            .WithOne(ua => ua.ExamResult)
            .HasForeignKey(ua => ua.ExamResultId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
