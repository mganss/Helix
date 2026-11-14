using System.Text;

namespace Helix;

/// <summary>Content served to the page at <c>https://app.helix.local/...</c> by <see cref="DesktopWindow.MapResources(string, Func{string, ResourceResponse?})"/>
/// or from embedded assets.</summary>
public sealed class ResourceResponse(ReadOnlyMemory<byte> content, string contentType, int statusCode = 200)
{
    public ReadOnlyMemory<byte> Content { get; } = content;
    public string ContentType { get; } = contentType;
    public int StatusCode { get; } = statusCode;
    /// <summary>Defaults to <c>no-cache</c>, so the page revalidates; use e.g. <c>max-age=86400</c> for content that never changes.</summary>
    public string CacheControl { get; init; } = "no-cache";

    public static ResourceResponse Text(string text, string contentType = "text/plain; charset=utf-8") => new(Encoding.UTF8.GetBytes(text), contentType);
    public static ResourceResponse Bytes(byte[] content, string contentType) => new(content, contentType);
    /// <summary>A file's bytes with a content type from its extension, or null when it does not exist.
    /// Never pass a path taken from the request without checking it stays inside a folder you serve.</summary>
    public static ResourceResponse? File(string path) =>
        System.IO.File.Exists(path) ? new(System.IO.File.ReadAllBytes(path), ContentTypeFor(path)) : null;
    public static ResourceResponse NotFound { get; } = new(Encoding.UTF8.GetBytes("Not found"), "text/plain; charset=utf-8", 404);
    internal static ResourceResponse ServerError { get; } = new(Encoding.UTF8.GetBytes("Error"), "text/plain; charset=utf-8", 500);

    public static string ContentTypeFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".html" or ".htm" => "text/html; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".js" or ".mjs" => "text/javascript; charset=utf-8",
        ".json" => "application/json; charset=utf-8",
        ".txt" => "text/plain; charset=utf-8",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".avif" => "image/avif",
        ".ico" => "image/x-icon",
        ".woff2" => "font/woff2",
        ".woff" => "font/woff",
        ".ttf" => "font/ttf",
        ".otf" => "font/otf",
        ".wasm" => "application/wasm",
        ".mp3" => "audio/mpeg",
        ".wav" => "audio/wav",
        ".ogg" => "audio/ogg",
        ".mp4" => "video/mp4",
        ".webm" => "video/webm",
        ".pdf" => "application/pdf",
        ".xml" => "application/xml",
        _ => "application/octet-stream"
    };
}
