namespace Iconoclast.Domain.Diagnostics;

// Why Android keeps a process in memory, from most to least protected. Android frees memory by
// killing processes from the bottom of this list.
public enum ProcessState
{
    Native,
    System,
    Persistent,
    Foreground,
    Visible,
    Perceptible,
    Service,
    Home,
    Previous,
    Cached,
    Other
}

public sealed record ProcessMemory(string Name, int Pid, long Bytes, ProcessState State);

// A snapshot of RAM: the phone's totals and what each process holds (proportional set size, so
// memory shared between processes is split between them rather than counted twice).
public sealed record MemoryUse(long TotalBytes, long FreeBytes, IReadOnlyList<ProcessMemory> Processes)
{
    // Part of FreeBytes: processes Android keeps for a quick restart and drops as soon as RAM is needed.
    public long CachedBytes { get; init; }
}
