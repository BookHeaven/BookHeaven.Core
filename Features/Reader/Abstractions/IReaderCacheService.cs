using BookHeaven.Core.Features.Reader.Models;
using BookHeaven.EbookManager.Entities;
using BookHeaven.EbookManager.Enums;

namespace BookHeaven.Core.Features.Reader.Abstractions;

public interface IReaderCacheService
{
    Task<int[]> LoadCachedPagesAsync(Guid bookId, string hash);
    Task SaveCachedPagesAsync(Guid bookId, Guid profileId, string hash, int[] pages);
    Task RemoveProfileAsync(Guid profileId);
    Task CacheContentAsync(Guid bookId, string ebookPath);
    Task CacheContentAsync(Guid bookId, Format format, Content content);
    Task<Content?> LoadCachedContentAsync(Guid bookId, Format format);
    void ClearCache(Guid bookId);
}