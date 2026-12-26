using System.Text.Json.Serialization;
using BookHeaven.Core.Entities.Base;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BookHeaven.Core.Entities;

public class BookCredit : BaseEntity
{
    public Guid BookCreditId { get; set; }
    public Guid BookId { get; set; }
    public Guid AuthorId { get; set; }

    /// <summary>
    /// Optional role of the author for this book, e.g. Penciller, Inker or Translator
    /// </summary>
    public string? Role { get; set; }

    [JsonIgnore]
    public Book Book { get; set; } = null!;
    public Author Author { get; set; } = null!;
}

internal class BookCreditConfig : BaseEntityConfig<BookCredit>
{
    public override void Configure(EntityTypeBuilder<BookCredit> builder)
    {
        base.Configure(builder);

        builder.HasKey(c => c.BookCreditId);
        builder.Property(c => c.BookCreditId).ValueGeneratedOnAdd();

        builder.Property(c => c.Role).HasMaxLength(50);

        builder.HasOne(c => c.Book)
            .WithMany(b => b.Credits)
            .HasForeignKey(c => c.BookId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(c => c.Author)
            .WithMany(a => a.Credits)
            .HasForeignKey(c => c.AuthorId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}