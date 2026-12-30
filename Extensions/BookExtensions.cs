using System.Globalization;
using BookHeaven.Core.Entities;
using BookHeaven.Core.Entities.Base;
using BookHeaven.Core.Enums;
using BookHeaven.Core.Helpers;

namespace BookHeaven.Core.Extensions;

public static class BookExtensions
{
	extension(Book book)
    {
	    public string FormattedFileName()
	    {
		    var seriesPosition = new List<string>();
		    if (book.Volume is not null)
		    {
			    seriesPosition.Add($"Vol {book.Volume:0}");
		    }
		    if (book.SeriesIndex is not null)
		    {
			    seriesPosition.Add($"{book.SeriesIndex:0.#}");
		    }

		    var series = book.Series is not null
			    ? $"{book.Series.Name}{(seriesPosition.Count > 0 ? $" ({string.Join(" - ", seriesPosition)})" : string.Empty)} - "
			    : book.Volume is not null ? $"Vol {book.Volume:0} - " : string.Empty;

		    return $"{(book.Author != null).Then($"{book.Author?.Name} - ")}{series}{book.Title}{book.Format.GetExtension()}";
	    }
	    public BookProgress Progress() => book.Progresses.First();

	    public BookStatus ReadingStatus()
	    {
		    if (book.Progress().EndDate != null)
		    {
			    return BookStatus.Finished;
		    }
        
		    if (book.Progress().ElapsedTime != TimeSpan.Zero || book.Progress().Progress > 0)
		    {
			    return BookStatus.Reading;
		    }

		    return BookStatus.New;
	    }
	    
	    public bool BelongsToCollection(Collection collection)
	    {
		    return collection switch
		    {
			    SimpleCollection simpleCollection => simpleCollection.BookIds.Contains(book.BookId),
			    SmartCollection smartCollection => new[] { book }.ApplyCollectionFilter(smartCollection).Any(),
			    _ => throw new NotImplementedException($"Collection type {collection.GetType().Name} not implemented")
		    };
	    }

	    public void UpdateFrom(Book updatedBook)
	    {
		    book.Title = updatedBook.Title;
		    book.AuthorId = updatedBook.AuthorId;
		    book.SeriesId = updatedBook.SeriesId;
		    book.Volume = updatedBook.Volume;
		    book.SeriesIndex = updatedBook.SeriesIndex;
		    book.ReadingDirection = updatedBook.ReadingDirection;
		    book.Publisher = updatedBook.Publisher;
		    book.PublishedDate = updatedBook.PublishedDate;
		    book.Description = updatedBook.Description;
		    book.ISBN10 = updatedBook.ISBN10;
		    book.ISBN13 = updatedBook.ISBN13;
		    book.ASIN = updatedBook.ASIN;
		    book.UUID = updatedBook.UUID;
		    book.Language = updatedBook.Language;
		    book.FileHash = updatedBook.FileHash;
	    }
    }

    extension(IEnumerable<Book> books)
    {
	    public IEnumerable<Book> ApplyDefaultSorting()
	    {
		    return books.OrderBy(b => b.Author?.Name).ThenBy(b => b.Series?.Name).ThenBy(b => b.Volume).ThenBy(b => b.SeriesIndex);
	    }

	    public IEnumerable<Book> ApplyCollectionFilter(Collection collection)
	    {
		    switch (collection)
		    {
			    case SimpleCollection simpleCollection:
				    return books.Where(b => simpleCollection.BookIds.Contains(b.BookId)).ToList();
			    case SmartCollection smartCollection:
				    // Include logic: OR between all includes, if all are empty include all
				    var hasAnyInclude = smartCollection.Authors.Include.Count > 0 ||
				                        smartCollection.Series.Include.Count > 0 ||
				                        smartCollection.Statuses.Include.Count > 0 ||
				                        smartCollection.Tags.Include.Count > 0;

				    var filtered = books.Where(b =>
					    !hasAnyInclude || (
						    (smartCollection.Authors.Include.Count > 0 && smartCollection.Authors.Include.Contains(b.AuthorId ?? Guid.Empty)) ||
						    (smartCollection.Series.Include.Count > 0 && smartCollection.Series.Include.Contains(b.SeriesId ?? Guid.Empty)) ||
						    (smartCollection.Statuses.Include.Count > 0 && smartCollection.Statuses.Include.Contains(b.ReadingStatus())) ||
						    (smartCollection.Tags.Include.Count > 0 && b.Tags.Any(t => smartCollection.Tags.Include.Contains(t.TagId)))
					    )
				    );

				    // Exclude logic: OR between all excludes
				    filtered = filtered.Where(b =>
					    (smartCollection.Authors.Exclude.Count == 0 || !smartCollection.Authors.Exclude.Contains(b.AuthorId ?? Guid.Empty)) &&
					    (smartCollection.Series.Exclude.Count == 0 || !smartCollection.Series.Exclude.Contains(b.SeriesId ?? Guid.Empty)) &&
					    (smartCollection.Statuses.Exclude.Count == 0 || !smartCollection.Statuses.Exclude.Contains(b.ReadingStatus())) &&
					    (smartCollection.Tags.Exclude.Count == 0 || !b.Tags.Any(t => smartCollection.Tags.Exclude.Contains(t.TagId)))
				    );

				    return filtered;
			    default:
				    throw new NotImplementedException($"Collection type {collection.GetType().Name} not implemented");
		    }
	    }

	    public int GetCountByStatus(BookStatus status) => books.Count(b => b.ReadingStatus() == status);
    }
}