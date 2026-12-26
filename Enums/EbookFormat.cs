using System.Text.Json.Serialization;

namespace BookHeaven.Core.Enums;

public enum EbookFormat
{
    [JsonIgnore]
    None = 0,
    Epub = 1,
    Pdf = 2,
    Cbz = 3,
    Cb7 = 4
}