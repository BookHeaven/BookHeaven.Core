using BookHeaven.Core.Abstractions.Messaging;
using BookHeaven.Core.Abstractions.Services;
using BookHeaven.Core.Entities;
using BookHeaven.Core.Shared;
using BookHeaven.Core.Extensions;
using Microsoft.EntityFrameworkCore;

namespace BookHeaven.Core.Features.Books;

public static class UpdateBook
{
    public sealed record Command(Book Book, string? CoverSourcePath, string? EpubSourcePath) : ICommand;

    internal class Handler(
        IDbContextFactory<DatabaseContext> dbContextFactory,
        IUrlBuilder urlBuilder) : ICommandHandler<Command>
    {
        public async ValueTask<Result> Handle(Command request, CancellationToken cancellationToken)
        {
            await using var context = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        
            var book = await context.Books
                .FirstOrDefaultAsync(b => b.BookId == request.Book.BookId, cancellationToken);
        
            if (book == null)
            {
                return new Error("Book not found");
            }
        
            book.UpdateFrom(request.Book);
        
            // New authors and series must be added before assigning the foreign key, as their id doesn't exist until then.
            // An empty foreign key can also come with an instance already saved through another book (bulk edit).
            if (request.Book.Author is { } mainAuthor)
            {
                var isNewAuthor = !await context.Authors.AnyAsync(a => a.AuthorId == mainAuthor.AuthorId, cancellationToken);
                if (isNewAuthor)
                {
                    context.Authors.Add(mainAuthor);
                }
                if (isNewAuthor || request.Book.AuthorId == Guid.Empty)
                {
                    book.AuthorId = request.Book.AuthorId = mainAuthor.AuthorId;
                }
            }
            if (request.Book.Series is { } series)
            {
                var isNewSeries = !await context.Series.AnyAsync(s => s.SeriesId == series.SeriesId, cancellationToken);
                if (isNewSeries)
                {
                    context.Series.Add(series);
                }
                if (isNewSeries || request.Book.SeriesId == Guid.Empty)
                {
                    book.SeriesId = request.Book.SeriesId = series.SeriesId;
                }
            }

            var existingCredits = await context.BookCredits
                .Where(c => c.BookId == book.BookId)
                .ToListAsync(cancellationToken);
            foreach (var existingCredit in existingCredits)
            {
                context.BookCredits.Remove(existingCredit);
            }

            foreach (var credit in request.Book.Credits)
            {
                var author = credit.Author is not null && credit.Author.AuthorId != Guid.Empty
                    ? await context.Authors.FirstOrDefaultAsync(a => a.AuthorId == credit.Author.AuthorId, cancellationToken)
                    : null;
                author ??= credit.Author;
                if (author is null)
                {
                    continue;
                }

                book.Credits.Add(new BookCredit
                {
                    BookId = book.BookId,
                    AuthorId = author.AuthorId,
                    Author = author,
                    Role = credit.Role
                });
            }

            try
            {
                await context.SaveChangesAsync(cancellationToken);
                await Utilities.StoreFile(request.CoverSourcePath, urlBuilder.CoverFilePath(book.BookId), cancellationToken);
                await Utilities.StoreFile(request.EpubSourcePath, urlBuilder.EbookFilePath(book.BookId, book.Format), cancellationToken);
                
            }
            catch (DbUpdateException)
            {
                return new Error("An error occurred while updating the book");
            }

            return Result.Success();
        }
    }
}