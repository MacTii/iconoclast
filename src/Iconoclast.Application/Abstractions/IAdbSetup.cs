namespace Iconoclast.Application.Abstractions;

// Getting adb onto the PC when it is not there yet. adb comes from Google under its own terms, so
// it is downloaded on the user's request rather than shipped with the app.
public interface IAdbSetup
{
    bool IsAdbAvailable { get; }

    // Google's page with the platform tools and the terms that come with them.
    string TermsUrl { get; }

    // Reports progress as a fraction from 0 to 1.
    Task InstallAsync(IProgress<double>? progress = null, CancellationToken ct = default);
}
