namespace Klakr.App;

/// <summary>
/// A monitor as offered in the Display tab dropdown: a stable <see cref="Id"/> to key presets
/// on, and a human <see cref="Label"/> to show. <c>ToString</c> is the label so the ComboBox
/// renders correctly without a template.
/// </summary>
public sealed record MonitorChoice(string Id, string Label)
{
    public override string ToString() => Label;
}
