using ExamHub.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExamHub.Infrastructure.Persistence.Configurations;

public class ExamConfiguration : IEntityTypeConfiguration<Exam>
{
    public void Configure(EntityTypeBuilder<Exam> builder)
    {
        builder.ToTable("Exams");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Title)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(e => e.Description)
            .HasMaxLength(2000);

        builder.Property(e => e.ModuleType)
            .IsRequired()
            .HasConversion<int>();

        builder.Property(e => e.DurationMinutes)
            .IsRequired();

        builder.Property(e => e.PassPercentage)
            .IsRequired();

        builder.Property(e => e.IsPublished)
            .IsRequired();

        builder.Property(e => e.AudioFilePath)
            .HasMaxLength(500);

        builder.Property(e => e.CreatedAt)
            .IsRequired();

        builder.HasMany(e => e.Questions)
            .WithOne(q => q.Exam)
            .HasForeignKey(q => q.ExamId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(e => e.ExamResults)
            .WithOne(er => er.Exam)
            .HasForeignKey(er => er.ExamId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
