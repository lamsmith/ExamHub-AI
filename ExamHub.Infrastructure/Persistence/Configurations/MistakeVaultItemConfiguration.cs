using ExamHub.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExamHub.Infrastructure.Persistence.Configurations;

public class MistakeVaultItemConfiguration : IEntityTypeConfiguration<MistakeVaultItem>
{
    public void Configure(EntityTypeBuilder<MistakeVaultItem> builder)
    {
        builder.ToTable("MistakeVaultItems");

        builder.HasKey(mv => mv.Id);

        builder.Property(mv => mv.UserId)
            .IsRequired()
            .HasMaxLength(450);

        builder.Property(mv => mv.IncorrectCount)
            .IsRequired();

        builder.Property(mv => mv.NextReviewDate)
            .IsRequired();

        builder.Property(mv => mv.IsMastered)
            .IsRequired();

        builder.HasIndex(mv => mv.UserId)
            .HasDatabaseName("IX_MistakeVaultItems_UserId");

        builder.HasIndex(mv => new { mv.UserId, mv.NextReviewDate, mv.IsMastered })
            .HasDatabaseName("IX_MistakeVaultItems_ReviewLookup");

        builder.HasOne(mv => mv.Question)
            .WithMany()
            .HasForeignKey(mv => mv.QuestionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
