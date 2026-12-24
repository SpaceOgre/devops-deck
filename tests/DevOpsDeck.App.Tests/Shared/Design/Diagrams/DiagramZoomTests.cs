using DevOpsDeck.App.Shared.Design.Diagrams;

namespace DevOpsDeck.App.Tests.Shared.Design.Diagrams;

/// <summary>Where a diagram shown large is, and how large.</summary>
public sealed class DiagramZoomTests
{
    [Test]
    [Arguments(1000, 500, 0.8, 0, 100)]
    [Arguments(2000, 6000, 0.1, 300, 0)]
    [Arguments(100, 100, 2, 300, 200)]
    public async Task At_first_all_of_it_is_shown_in_the_middle(double width, double height, double scale, double x, double y)
    {
        var zoom = new DiagramZoom();
        zoom.Take(width, height, 800, 600);

        await Assert.That((zoom.Scale, zoom.X, zoom.Y, zoom.IsFitted)).IsEqualTo((scale, x, y, true));
    }

    [Test]
    public async Task What_is_under_the_pointer_stays_there()
    {
        var zoom = new DiagramZoom();
        zoom.Take(1000, 750, 800, 600);
        zoom.ZoomAt(200, 300, 2);

        await Assert.That((zoom.Scale, zoom.X, zoom.Y, zoom.IsFitted)).IsEqualTo((1.6, -200, -300, false));
    }

    [Test]
    public async Task It_cannot_be_moved_or_zoomed_out_of_sight()
    {
        var zoom = new DiagramZoom();
        zoom.Take(1000, 750, 800, 600);
        zoom.Move(50, 50);
        await Assert.That((zoom.X, zoom.Y, zoom.IsFitted)).IsEqualTo((0, 0, true));

        for (var i = 0; i < 40; i++)
        {
            zoom.Zoom(DiagramZoom.Step);
        }

        await Assert.That(zoom.Scale).IsEqualTo(4);
        zoom.Move(100_000, -100_000);
        await Assert.That((zoom.X, zoom.Y)).IsEqualTo((0, 600 - (750 * 4)));

        for (var i = 0; i < 80; i++)
        {
            zoom.Zoom(1 / DiagramZoom.Step);
        }

        await Assert.That(zoom.Scale).IsEqualTo(0.8);
    }

    [Test]
    public async Task Another_window_size_fits_it_again_until_it_was_zoomed()
    {
        var zoom = new DiagramZoom();
        zoom.Take(1000, 750, 800, 600);
        zoom.Take(1000, 750, 400, 300);
        await Assert.That(zoom.Scale).IsEqualTo(0.4);

        zoom.Zoom(2);
        zoom.Take(1000, 750, 800, 600);
        await Assert.That(zoom.Scale).IsEqualTo(0.8);
        zoom.Fit();
        await Assert.That(zoom.IsFitted).IsTrue();
    }
}
