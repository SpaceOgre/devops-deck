namespace DevOpsDeck.App.Shared.Panes;

/// <summary>One key the footer names for the side pane's tab: <c>F</c> <c>steps / log</c>.</summary>
/// <param name="Keys">The key as <c>KeyHint</c> shows it.</param>
/// <param name="Text">What it does.</param>
public sealed record FooterKey(string Keys, string Text);
