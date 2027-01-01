using System.Reflection;
using BookHeaven.Core.Enums;

namespace BookHeaven.Core.Extensions;

[AttributeUsage(AttributeTargets.Field)]
public sealed class StringValueAttribute(string resourceKey) : Attribute
{
    public string ResourceKey { get; } = resourceKey;
    public string Value => Translations.ResourceManager.GetString(ResourceKey) ?? ResourceKey;
}
public static class EnumExtensions
{
    public static string StringValue<T>(this T value) where T : Enum
    {
        var fieldName = value.ToString();
        var field = typeof(T).GetField(fieldName, BindingFlags.Public | BindingFlags.Static);
        var resourceKey = field?.GetCustomAttribute<StringValueAttribute>()?.ResourceKey;
        return resourceKey is null
            ? fieldName
            : Translations.ResourceManager.GetString(resourceKey) ?? fieldName;
    }
    
    public static string GetExtension(this EbookFormat format) => format switch
    {
        EbookFormat.Epub => ".epub",
        EbookFormat.Pdf => ".pdf",
        EbookFormat.Cbz => ".cbz",
        EbookFormat.Cb7 => ".cb7",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null)
    };
    
    public static EbookFormat GetFormatByExtension(string extension) => extension.ToLowerInvariant() switch
    {
        ".epub" => EbookFormat.Epub,
        ".pdf" => EbookFormat.Pdf,
        ".cbz" => EbookFormat.Cbz,
        ".cb7" => EbookFormat.Cb7,
        _ => throw new ArgumentOutOfRangeException(nameof(extension), extension, null)
    };
    
    public static string GetMimeType(this EbookFormat format) => format switch
    {
        EbookFormat.Epub => "application/epub+zip",
        EbookFormat.Pdf => "application/pdf",
        EbookFormat.Cbz => "application/vnd.comicbook+zip",
        EbookFormat.Cb7 => "application/x-cb7",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null)
    };
}
