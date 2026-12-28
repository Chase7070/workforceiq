namespace WorkforceIQ.Api;

/// <summary>Checking: a second person has not approved it yet. Rejected: the simulated accounting system refused it.</summary>
public enum BatchStatus { Checking, Accepted, Rejected, Cancelled }

/// <summary>A set of journals that Finance sends to the accounting system together. That system is simulated.</summary>
public class LedgerBatch
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
    public BatchStatus Status { get; set; }
    public DateOnly UpTo { get; set; }
    /// <summary>Kept on the batch, so a cancelled one still says what it held.</summary>
    public int Count { get; set; }
    public decimal Total { get; set; }
    public int PreparedById { get; set; }
    public Employee PreparedBy { get; set; } = null!;
    public DateTimeOffset PreparedAt { get; set; }
    public int? SentById { get; set; }
    public Employee? SentBy { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public string Reply { get; set; } = "";
    public List<LedgerEntry> Entries { get; set; } = [];
}

/// <summary>One balanced journal: the same amount on one debit and one credit account.</summary>
public class LedgerEntry
{
    public int Id { get; set; }
    public int BatchId { get; set; }
    public LedgerBatch Batch { get; set; } = null!;
    /// <summary>What it came from, for example payment:12. It is unique, so nothing can reach the accounts twice.</summary>
    public string Source { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Reference { get; set; } = "";
    public string Description { get; set; } = "";
    public DateOnly Date { get; set; }
    /// <summary>The day it counts in the accounts. Later than Date only when that month was already closed.</summary>
    public DateOnly PostOn { get; set; }
    public string Debit { get; set; } = "";
    public string Credit { get; set; } = "";
    public decimal Amount { get; set; }
    public int? ClaimId { get; set; }
}

/// <summary>The accounts are closed up to and including this day.</summary>
public class LedgerClosing
{
    public int Id { get; set; }
    public DateOnly Until { get; set; }
    public int ClosedById { get; set; }
    public Employee ClosedBy { get; set; } = null!;
    public DateTimeOffset ClosedAt { get; set; }
}

public record PrepareBatch(DateOnly UpTo);
public record CloseMonth(DateOnly Month);
