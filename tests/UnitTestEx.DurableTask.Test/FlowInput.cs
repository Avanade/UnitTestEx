namespace UnitTestEx.DurableTask.Test;

/// <summary>Supplies an activity value and a wall-clock orchestration timeout.</summary>
/// <param name="Value">The activity input.</param>
/// <param name="Timeout">The test-controlled timer delay.</param>
public sealed record FlowInput(string Value, TimeSpan Timeout);
