namespace Iconoclast.Infrastructure;

internal static class Download
{
    // Long enough for Apple's 200 MB installer on a slow line; the timeout covers the whole transfer.
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(30) };

    // Reports the fraction done, from 0 to 1, when the server says how big the file is.
    public static async Task ToFileAsync(string url, string path, IProgress<double>? progress, CancellationToken ct)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength;

        await using var source = await response.Content.ReadAsStreamAsync(ct);
        await using var file = File.Create(path);
        var buffer = new byte[81920];
        long done = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, ct)) > 0)
        {
            await file.WriteAsync(buffer.AsMemory(0, read), ct);
            done += read;
            if (total is > 0)
                progress?.Report((double)done / total.Value);
        }
    }

    public static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
            else if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
