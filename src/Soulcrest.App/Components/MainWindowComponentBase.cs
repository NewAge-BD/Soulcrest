using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Soulcrest.App.Services;

namespace Soulcrest.App.Components;

/// <summary>
/// Default base of the pages (see _Imports.razor). Skips rendering while the main window is minimized. Outside the main
/// window, for example on an overlay surface, no visibility is supplied and nothing changes.
/// </summary>
public abstract class MainWindowComponentBase : ComponentBase
{
    private Action? _render;

    [CascadingParameter(Name = MainRoot.VisibilityName)] public MainWindowVisibility? MainWindow { get; set; }

    protected override bool ShouldRender() => !DeferUntilShown(_render ??= () => _ = InvokeAsync(StateHasChanged));

    /// <summary>True while minimized; the refresh then runs once when the window returns.</summary>
    protected bool DeferUntilShown(Action refresh) => MainWindow?.Defer(refresh) == true;
}

/// <summary>Root of the main window. Supplies its visibility to every page below it.</summary>
public sealed class MainRoot : ComponentBase
{
    internal const string VisibilityName = "MainWindowVisibility";

    [Inject] private MainWindowVisibility Visibility { get; set; } = default!;

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenComponent<CascadingValue<MainWindowVisibility>>(0);
        builder.AddComponentParameter(1, "Name", VisibilityName);
        builder.AddComponentParameter(2, "Value", Visibility);
        builder.AddComponentParameter(3, "IsFixed", true);
        builder.AddComponentParameter(4, "ChildContent", (RenderFragment)(content =>
        {
            content.OpenComponent<Main>(0);
            content.CloseComponent();
        }));
        builder.CloseComponent();
    }
}
