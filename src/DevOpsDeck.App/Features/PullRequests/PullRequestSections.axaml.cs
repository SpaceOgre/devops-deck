using Avalonia.Controls;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>The pull request groups of a <see cref="PullRequestPanel"/>, each a list sharing one selection.</summary>
public partial class PullRequestSections : UserControl
{
    public PullRequestSections() => InitializeComponent();
}
