namespace BundleFerry.Core;

public record Repository(string Path, string Current, string[] Branches, bool Dirty);
public record Revision(string Id, string Subject, string Author, string Date)
{
    public string Short => Id[..Math.Min(9, Id.Length)];
}

public record BranchInfo(string Branch, string Tip, string? Peer, int? Pending);
public record ExportPlan(string Repository, string Branch, string Tip, string? Base, int Count, Revision[] Revisions);
public record Package(string Path, string Digest, bool HasChecksum, long Size);
public enum Integration { Initialize, UpToDate, FastForward, Merge, Conflicts, NewBranch }
public record Preview(
    Package Package, string Target, string Branch, string Incoming, string? Current, string? Tip,
    Integration Mode, int Ahead, int Behind, Revision[] Revisions, string[] Conflicts, string Diff,
    string? Obstacle, bool IsNew)
{
    public string ReviewBranch => "ferry/incoming-" + Incoming[..12];
    public string? Backup => Tip is null ? null : "refs/bundleferry/previous/" + Branch;
}

public record Receipt(string Message, string? RecoveryRef = null);
