using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>The view tests are only as strict as this helper, so it must refuse what a user cannot do either.</summary>
public sealed class RenderedViewTests
{
    [Fact]
    public async Task OperatesTheConnectedControlAndShowsTheResult()
    {
        await using var provider = Services();
        await using var renderer = new ViewRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var view = await renderer.RenderAsync<Sample>();
        Assert.Contains("count 0", await view.Html());
        Assert.Contains("count 1", await view.Click(".outer #add"));
        Assert.Contains("count 5", await view.Change("input[type='number']", "5"));
        Assert.Contains("count 5", await view.Change("input", "5", label: "Amount"));
        Assert.Contains("count 6", await view.ClickFirst("button"));
    }

    [Theory]
    [InlineData("#missing")] // no such control
    [InlineData("button")] // several controls, so the target would be a guess
    [InlineData("#off")] // disabled itself
    [InlineData("#fieldset-off")] // disabled by its fieldset
    [InlineData("#in-hidden-section")] // not on screen
    [InlineData("#unconnected")] // visible, but without a handler
    public async Task RefusesControlsAUserCouldNotOperate(string selector)
    {
        await using var provider = Services();
        await using var renderer = new ViewRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var view = await renderer.RenderAsync<Sample>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => view.Click(selector));
        Assert.Contains("count 0", await view.Html());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunsAfterRenderOnlyOnRequestAndWaitsForIt(bool afterRender)
    {
        await using var provider = Services();
        await using var renderer = new ViewRenderer(provider, provider.GetRequiredService<ILoggerFactory>(), afterRender);
        var view = await renderer.RenderAsync<Started>();
        Assert.Contains(afterRender ? "started" : "waiting", await view.Html());
        Assert.Equal(afterRender ? 1 : 0, (await view.Component<Started>()).FirstRenders);
        var html = await view.Run(() => { });
        Assert.Equal(await view.Html(), html);
    }

    private static ServiceProvider Services() => new ServiceCollection().AddLogging().BuildServiceProvider();

    private sealed class Started : ComponentBase
    {
        private bool _started;
        public int FirstRenders { get; private set; }
        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, _started ? "started" : "waiting");
        protected override async Task OnAfterRenderAsync(bool firstRender)
        {
            if (!firstRender) return;
            FirstRenders++;
            await Task.Yield(); // like a JavaScript call that answers later
            _started = true;
            StateHasChanged();
        }
    }

    private sealed class Sample : ComponentBase
    {
        private int _count;
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "div");
            builder.AddAttribute(1, "class", "box outer");
            Button("add");
            Button("off", disabled: true);
            Button("unconnected", connected: false);
            builder.OpenElement(40, "fieldset");
            builder.AddAttribute(41, "disabled", true);
            Button("fieldset-off");
            builder.CloseElement();
            builder.OpenElement(50, "section");
            builder.AddAttribute(51, "hidden", true);
            Button("in-hidden-section");
            builder.CloseElement();
            builder.OpenElement(60, "label");
            builder.AddContent(61, "Amount");
            builder.OpenElement(62, "input");
            builder.AddAttribute(63, "type", "number");
            builder.AddAttribute(64, "onchange", EventCallback.Factory.Create<ChangeEventArgs>(this, change => _count = int.Parse((string)change.Value!)));
            builder.CloseElement();
            builder.CloseElement();
            builder.AddContent(70, $"count {_count}");
            builder.CloseElement();

            void Button(string id, bool disabled = false, bool connected = true)
            {
                builder.OpenElement(10, "button");
                builder.AddAttribute(11, "id", id);
                builder.AddAttribute(12, "disabled", disabled);
                if (connected) builder.AddAttribute(13, "onclick", EventCallback.Factory.Create<Microsoft.AspNetCore.Components.Web.MouseEventArgs>(this, () => _count++));
                builder.CloseElement();
            }
        }
    }
}
