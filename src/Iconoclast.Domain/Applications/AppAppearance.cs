namespace Iconoclast.Domain.Applications;

// How an app presents itself on the phone's launcher: its display name and icon image
// (PNG/WEBP bytes). Either part may be missing when the APK does not declare it.
public sealed record AppAppearance(string? Label, byte[]? Icon);
