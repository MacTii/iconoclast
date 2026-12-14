using Iconoclast.Domain.Devices;

namespace Iconoclast.App.ViewModels;

/// Presentation-only grouping of flat <see cref="DeviceSpec"/> rows into themed
/// cards (Hardware, Software, …) so the Dashboard reads as sections, not one wall of text.
public sealed record SpecGroupVm(string Icon, string Title, IReadOnlyList<DeviceSpec> Items);
