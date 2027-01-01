using BookHeaven.Core.Abstractions.Services;
using BookHeaven.Core.Events;
using BookHeaven.Core.Services;
using BookHeaven.Core.Features.BookAnnotations.Abstractions;
using BookHeaven.Core.Features.Reader.Abstractions;
using Microsoft.Extensions.Logging;

namespace BookHeaven.Core.Features.Books;

public static class DeleteBook
{
    public sealed record Command(Guid BookId) : ICommand;

    internal class CommandHandler(
        ILogger<CommandHandler> logger,
        IDbContextFactory<DatabaseContext> dbContextFactory,
        IReaderCacheService readerCacheService,
        IUrlBuilder urlBuilder,
        GlobalEventsService globalEventsService,
        IDeletedAnnotationHistory deletedAnnotationHistory) : ICommandHandler<Command>
    {
        public async ValueTask<Result> Handle(Command request, CancellationToken cancellationToken)
        {
            await using var context = await dbContextFactory.CreateDbContextAsync(cancellationToken);

            var book = await context.Books
                .FirstOrDefaultAsync(b => b.BookId == request.BookId, cancellationToken);

            if (book == null)
            {
                return new Error(Translations.BOOK_NOT_FOUND);
            }


            try
            {
                readerCacheService.ClearCache(request.BookId);
                if(File.Exists(urlBuilder.EbookFilePath(request.BookId, book.Format))) File.Delete(urlBuilder.EbookFilePath(request.BookId, book.Format));
                if(File.Exists(urlBuilder.CoverFilePath(request.BookId))) File.Delete(urlBuilder.CoverFilePath(request.BookId));
                context.Books.Remove(book);
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to delete book with ID {BookId}", request.BookId);
                return new Error(Translations.BOOK_DELETE_FAILED);
            }
           

            try
            {
                await deletedAnnotationHistory.ClearBookAsync(request.BookId, cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to clear pending annotation deletions for book {BookId}", request.BookId);
            }

            await globalEventsService.Publish(new BookDeleted(request.BookId));

            return Result.Success();
        }
    }
}