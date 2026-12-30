using System.Drawing;
using System.Windows.Forms;
using Soulcrest.App.Capture;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class RegionSelectorTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EscapeOrFocusLossCancelsSelection(bool escape)
    {
        RunSta(() =>
        {
            using var image = new Bitmap(100, 100);
            using var form = Create(image);
            form._activated = true;
            form._start = new Point(10, 10);
            if (escape)
                Assert.True(form.Press(Keys.Escape));
            else
                form.LoseFocus();
            Assert.Null(form.Result);
            Assert.Equal(DialogResult.Cancel, form.DialogResult);
            Assert.False(form.Capture);
        });
    }

    [Fact]
    public void SuccessfulSelectionSurvivesDeactivationWhileClosing()
    {
        RunSta(() =>
        {
            using var image = new Bitmap(100, 100);
            using var form = Create(image);
            form._activated = true;
            form._start = new Point(10, 10);
            form._selection = new Rectangle(10, 10, 30, 40);
            form.ReleaseMouse(new(40, 50));
            form.LoseFocus();
            Assert.Equal(new Rectangle(-90, 10, 30, 40), form.Result);
            Assert.Equal(DialogResult.OK, form.DialogResult);
        });
    }

    private static RegionSelectorForm Create(Bitmap image) => new(image, new Rectangle(-100, 0, 100, 100), "test");
    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() => { try { action(); } catch (Exception e) { error = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }
}
