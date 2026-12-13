using Iconoclast.Domain.Changes;

namespace Iconoclast.Application.Abstractions;

public interface IChangeLog
{
    Task<long> AppendAsync(ChangeRecord record, CancellationToken ct = default);
    Task<IReadOnlyList<ChangeRecord>> GetForDeviceAsync(string serial, CancellationToken ct = default);
    Task MarkRevertedAsync(long id, CancellationToken ct = default);
}
