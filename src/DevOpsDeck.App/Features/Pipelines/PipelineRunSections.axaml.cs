using Avalonia.Controls;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>The "Running" and "Failed" groups of a <see cref="PipelineRunPanel"/>, each a list sharing one selection.</summary>
public partial class PipelineRunSections : UserControl
{
    public PipelineRunSections() => InitializeComponent();
}
