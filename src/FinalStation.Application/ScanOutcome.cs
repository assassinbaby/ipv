using FinalStation.Domain;

namespace FinalStation.Application;

/// <summary>What happened to a scan. The screen reacts to the kind of outcome.</summary>
public abstract record ScanOutcome;

/// <summary>First scan of the part: judged OK or NG and saved.</summary>
public sealed record ScanCompleted(ScanRecord Record) : ScanOutcome;

/// <summary>The part was scanned before: nothing is saved until a person approves it (see <see cref="ApproveRescanUseCase"/>).</summary>
public sealed record RescanRequired(ScanRecord Previous, IReadOnlyList<StationCheck> Checks) : ScanOutcome;

/// <summary>The part was already OK Verified: shown read-only, nothing is saved.</summary>
public sealed record AlreadyVerified(ScanRecord Record) : ScanOutcome;

/// <summary>The scan was not accepted (empty scan, no part code selected).</summary>
public sealed record ScanRejected(string Reason) : ScanOutcome;
