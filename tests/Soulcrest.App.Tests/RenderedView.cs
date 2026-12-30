using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.HtmlRendering.Infrastructure;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging;

namespace Soulcrest.App.Tests;

#pragma warning disable BL0006 // Reading the render tree is the only way to reach the real event handlers without a browser.

/// <summary>
/// Renders production components and operates them like a user: by clicking, typing and submitting.
/// Prefer this to calling private handlers, which also succeeds when no control is connected to them.
/// </summary>
/// <param name="afterRender">Runs OnAfterRender like the app does, for views that start their JavaScript there.</param>
internal sealed class ViewRenderer(IServiceProvider services, ILoggerFactory logs, bool afterRender = false) : StaticHtmlRenderer(services, logs)
{
    private readonly Dictionary<int, IComponent> _roots = [];
    private readonly Dictionary<int, int> _renders = [];

    // The base class reports every display update as cancelled, which skips OnAfterRender.
    protected override Task UpdateDisplayAsync(in RenderBatch renderBatch)
    {
        foreach (var drawn in renderBatch.UpdatedComponents.Array.Take(renderBatch.UpdatedComponents.Count))
            _renders[drawn.ComponentId] = _renders.GetValueOrDefault(drawn.ComponentId) + 1;
        return afterRender ? Task.CompletedTask : base.UpdateDisplayAsync(renderBatch);
    }

    public Task<RenderedView> RenderAsync<T>(params (string Name, object? Value)[] parameters) where T : IComponent => Dispatcher.InvokeAsync(async () =>
    {
        var root = InstantiateComponent(typeof(T));
        var id = AssignRootComponentId(root);
        _roots.Add(id, root);
        await RenderRootComponentAsync(id, Parameters(parameters));
        return new RenderedView(this, id);
    });

    public Task<RenderedView> RenderAsync<T>(Dictionary<string, object?> parameters) where T : IComponent =>
        RenderAsync<T>([.. parameters.Select(parameter => (parameter.Key, parameter.Value))]);

    /// <summary>Whether a closed view is let go of; one forgotten subscription to a service would keep it and its work alive.</summary>
    public static async Task<bool> ReleasesAsync<T>(IServiceProvider services, params (string Name, object? Value)[] parameters) where T : IComponent
    {
        var closed = await OpenAndCloseAsync<T>(services, parameters);
        for (var attempt = 0; attempt < 10 && closed.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        return !closed.IsAlive;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> OpenAndCloseAsync<T>(IServiceProvider services, (string Name, object? Value)[] parameters) where T : IComponent
    {
        await using var renderer = new ViewRenderer(services, (ILoggerFactory)services.GetService(typeof(ILoggerFactory))!);
        return new(await (await renderer.RenderAsync<T>(parameters)).Component<T>());
    }

    // Callers would otherwise bind to a Renderer member, which Blazor marks as internal API.
    public ValueTask CloseAsync() => DisposeAsync();

    internal Task SetAsync(int id, (string Name, object? Value)[] parameters) =>
        Dispatcher.InvokeAsync(() => RenderRootComponentAsync(id, Parameters(parameters)));

    internal Task RemoveAsync(int id) => Dispatcher.InvokeAsync(() => { _roots.Remove(id); RemoveRootComponent(id); });

    internal Task<string> MarkupAsync(int id) => Dispatcher.InvokeAsync(() =>
    {
        using var writer = new StringWriter();
        WriteComponentHtml(id, writer);
        return writer.ToString();
    });

    internal Task<Element> FindAsync(int id, string selector, string? text) => Dispatcher.InvokeAsync(() => Find(id, selector, text, false));

    /// <summary>The value the view passes to the one component of this type, for content only a browser would render.</summary>
    internal Task<object?> ParameterAsync<T>(int id, string name) => Dispatcher.InvokeAsync(() =>
    {
        var all = new List<Dictionary<string, object?>>();
        CollectParameters(id, typeof(T), all);
        return all.Single()[name];
    });

    internal Task FireAsync(int id, string selector, string? text, bool first, string name, EventArgs args) => Dispatcher.InvokeAsync(() =>
    {
        var element = Find(id, selector, text, first);
        // The pointer also enters every element around the one below it.
        if (name == "onmouseenter") while (!element.Handlers.ContainsKey(name) && element.Parent is { } outer) element = outer;
        if (element.Disabled) throw new InvalidOperationException($"'{selector}' is disabled; a user cannot operate it.");
        if (element.Hidden) throw new InvalidOperationException($"'{selector}' is hidden; a user cannot reach it.");
        return element.Handlers.TryGetValue(name, out var handler)
            ? DispatchEventAsync(handler, null, args)
            : throw new InvalidOperationException($"'{selector}' has no {name} handler.");
    });

    // The view asks for a redraw from the other thread, which has to wait until this event is handled.
    internal Task FireDuringAsync(Action outside, int id, string selector, string name, EventArgs args) => Dispatcher.InvokeAsync(() =>
    {
        // Not a task: waiting for one may run it right here.
        var other = new Thread(() => outside());
        other.Start();
        other.Join();
        return FireAsync(id, selector, null, false, name, args);
    });

    internal Task RunAsync(Action action) => Dispatcher.InvokeAsync(action);

    internal Task<T> ComponentAsync<T>(int id) where T : IComponent => Dispatcher.InvokeAsync(() =>
    {
        var all = new List<(int Id, IComponent Component)> { (id, _roots[id]) };
        CollectComponents(id, all);
        return all.Select(entry => entry.Component).OfType<T>().Single();
    });

    /// <summary>How often the components of this type that the view shows now were drawn so far.</summary>
    internal Task<int> RendersAsync<T>(int id) where T : IComponent => Dispatcher.InvokeAsync(() =>
    {
        var all = new List<(int Id, IComponent Component)> { (id, _roots[id]) };
        CollectComponents(id, all);
        var shown = all.Where(entry => entry.Component is T).ToArray();
        return shown.Length == 0 ? throw new InvalidOperationException($"The view shows no {typeof(T).Name}.") : shown.Sum(entry => _renders.GetValueOrDefault(entry.Id));
    });

    private void CollectComponents(int componentId, List<(int Id, IComponent Component)> all)
    {
        var frames = GetCurrentRenderTreeFrames(componentId);
        foreach (var frame in frames.Array.Take(frames.Count).Where(frame => frame.FrameType == RenderTreeFrameType.Component))
        {
            all.Add((frame.ComponentId, frame.Component));
            CollectComponents(frame.ComponentId, all);
        }
    }

    private static ParameterView Parameters((string Name, object? Value)[] parameters) =>
        ParameterView.FromDictionary(parameters.ToDictionary(parameter => parameter.Name, parameter => parameter.Value));

    private Element Find(int id, string selector, string? text, bool first)
    {
        var all = new List<Element>();
        Collect(id, null, all);
        var path = Regex.Matches(selector, @"(?:[^\s\[]|\[[^\]]*\])+").Select(part => part.Value).ToArray();
        var found = all.Where(element => element.Matches(path) && (text is null || element.Label == text)).ToArray();
        return found.Length == 1 || first && found.Length > 1 ? found[0]
            : throw new InvalidOperationException($"Expected one '{selector}'{(text is null ? "" : $" with the text '{text}'")}, found {found.Length}.");
    }

    private void CollectParameters(int componentId, Type type, List<Dictionary<string, object?>> all)
    {
        var frames = GetCurrentRenderTreeFrames(componentId);
        for (var index = 0; index < frames.Count; index++)
        {
            var frame = frames.Array[index];
            if (frame.FrameType != RenderTreeFrameType.Component) continue;
            if (frame.ComponentType == type)
                all.Add(frames.Array.Skip(index + 1).Take(frame.ComponentSubtreeLength - 1)
                    .ToDictionary(parameter => parameter.AttributeName, parameter => (object?)parameter.AttributeValue));
            else CollectParameters(frame.ComponentId, type, all);
        }
    }

    private void Collect(int componentId, Element? parent, List<Element> all)
    {
        var frames = GetCurrentRenderTreeFrames(componentId);
        Collect(frames.Array, 0, frames.Count, parent, all);
    }

    private void Collect(RenderTreeFrame[] frames, int start, int end, Element? parent, List<Element> all)
    {
        for (var index = start; index < end; index++)
        {
            ref var frame = ref frames[index];
            switch (frame.FrameType)
            {
                case RenderTreeFrameType.Element:
                    var element = new Element(frame.ElementName, parent) { Key = frame.ElementKey };
                    var last = index + frame.ElementSubtreeLength;
                    for (index++; index < last && frames[index].FrameType == RenderTreeFrameType.Attribute; index++)
                    {
                        element.Attributes[frames[index].AttributeName] = frames[index].AttributeValue;
                        if (frames[index].AttributeEventHandlerId > 0) element.Handlers[frames[index].AttributeName] = frames[index].AttributeEventHandlerId;
                    }
                    all.Add(element);
                    Collect(frames, index, last, element, all);
                    index = last - 1;
                    break;
                case RenderTreeFrameType.Component:
                    Collect(frame.ComponentId, parent, all);
                    index += frame.ComponentSubtreeLength - 1;
                    break;
                case RenderTreeFrameType.Text:
                    parent?.Append(frame.TextContent);
                    break;
                case RenderTreeFrameType.Markup:
                    parent?.Append(WebUtility.HtmlDecode(Regex.Replace(frame.MarkupContent, "<[^>]*>", "")));
                    break;
            }
        }
    }

    internal sealed class Element(string name, Element? parent)
    {
        public Dictionary<string, object?> Attributes { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, ulong> Handlers { get; } = new(StringComparer.Ordinal);
        public StringBuilder Text { get; } = new();
        public object? Key { get; init; }

        /// <summary>The own text, or for a field without text that of the label around it.</summary>
        public string Label => Text.ToString().Trim() is { Length: > 0 } own ? own : name != "label" && parent is { } outer ? outer.Enclosing ?? "" : "";
        private string? Enclosing => name == "label" ? Text.ToString().Trim() : parent?.Enclosing;

        /// <summary>Like in the browser, a disabled fieldset disables everything inside it.</summary>
        public bool Disabled => Attributes.GetValueOrDefault("disabled") is not (null or false) || parent is { } outer && outer.DisablesContent;
        private bool DisablesContent => name == "fieldset" && Attributes.GetValueOrDefault("disabled") is not (null or false) || parent?.DisablesContent == true;

        /// <summary>Hidden itself or inside a hidden area, such as a section that is not open.</summary>
        public bool Hidden => Attributes.GetValueOrDefault("hidden") is not (null or false) || parent?.Hidden == true;

        public void Append(string text) { Text.Append(text); parent?.Append(text); }

        public bool Matches(string[] path)
        {
            if (!Matches(path[^1])) return false;
            var remaining = path.Length - 2;
            for (var ancestor = parent; ancestor is not null && remaining >= 0; ancestor = ancestor.Parent)
                if (ancestor.Matches(path[remaining])) remaining--;
            return remaining < 0;
        }

        public Element? Parent => parent;

        // Supported: tag, #id, .class, [attribute] and [attribute='value'], combined and nested with spaces.
        private bool Matches(string part)
        {
            var match = Regex.Match(part, @"^([a-z][\w-]*)?(#[\w-]+|\.[\w-]+|\[[^\]]+\])*$");
            if (!match.Success) throw new ArgumentException($"Unsupported selector '{part}'.");
            return (!match.Groups[1].Success || match.Groups[1].Value == name) && match.Groups[2].Captures.All(capture => capture.Value[0] switch
            {
                '#' => Value("id") == capture.Value[1..],
                '.' => Value("class")?.Split(' ').Contains(capture.Value[1..]) == true,
                _ => capture.Value[1..^1].Split('=', 2) is var pair && Attributes.TryGetValue(pair[0], out var value)
                    && (pair.Length == 1 ? value is not (null or false) : value?.ToString() == pair[1].Trim('\'', '"'))
            });
        }

        private string? Value(string attribute) => Attributes.GetValueOrDefault(attribute)?.ToString();
    }
}

/// <summary>One rendered component. Every action needs exactly one enabled element and returns the markup afterwards.</summary>
internal sealed class RenderedView(ViewRenderer renderer, int id)
{
    public async Task<string> Html() => WebUtility.HtmlDecode(await Markup());
    /// <summary>The markup as a browser would load it, with its entities.</summary>
    public Task<string> Markup() => renderer.MarkupAsync(id);
    /// <summary>Closes the view, as leaving a page does.</summary>
    public Task Remove() => renderer.RemoveAsync(id);
    public Task<string> Click(string selector, string? text = null) => Fire(selector, text, "onclick", new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
    public Task<string> ClickFirst(string selector) => Fire(selector, null, "onclick", new Microsoft.AspNetCore.Components.Web.MouseEventArgs(), first: true);
    public Task<string> Change(string selector, object value, string? label = null) => Fire(selector, label, "onchange", new ChangeEventArgs { Value = value });
    public Task<string> ChangeFirst(string selector, object value) => Fire(selector, null, "onchange", new ChangeEventArgs { Value = value }, first: true);
    public Task<string> Input(string selector, string value) => Fire(selector, null, "oninput", new ChangeEventArgs { Value = value });
    public Task<string> Submit(string selector) => Fire(selector, null, "onsubmit", EventArgs.Empty);
    public Task<string> Hover(string selector) => Fire(selector, null, "onmouseenter", new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
    public Task<string> PointAt(string selector) => Fire(selector, null, "onpointerover", new Microsoft.AspNetCore.Components.Web.PointerEventArgs());
    public Task<string> Focus(string selector) => Fire(selector, null, "onfocus", new Microsoft.AspNetCore.Components.Web.FocusEventArgs());
    public Task<string> FocusIn(string selector) => Fire(selector, null, "onfocusin", new Microsoft.AspNetCore.Components.Web.FocusEventArgs());
    public Task<string> FocusOut(string selector) => Fire(selector, null, "onfocusout", new Microsoft.AspNetCore.Components.Web.FocusEventArgs());
    public Task<string> Press(string selector, string key) => Fire(selector, null, "onkeydown", new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = key });

    /// <summary>Opens the app's own selection list (ItemSelect) that carries this attribute.</summary>
    public Task<string> OpenList(string selector) => ClickFirst(selector + " .item-select-trigger");
    public async Task<string> Choose(string selector, int value)
    {
        await OpenList(selector);
        return await Click($"{selector} [data-item-select-option='{value}']");
    }

    /// <summary>Changes a field at the moment something else changes the data, before the view could draw that.</summary>
    public async Task<string> ChangeDuring(Action outside, string selector, object value)
    {
        await renderer.FireDuringAsync(outside, id, selector, "onchange", new ChangeEventArgs { Value = value });
        return await Html();
    }

    public async Task<TValue> Parameter<T, TValue>(string name) => (TValue)(await renderer.ParameterAsync<T>(id, name))!;
    public Task<string> FailToLoad(string selector) => Fire(selector, null, "onerror", new Microsoft.AspNetCore.Components.Web.ErrorEventArgs());
    public async Task<bool> IsDisabled(string selector, string? text = null) => (await renderer.FindAsync(id, selector, text)).Disabled;

    /// <summary>A field with a new identity is built again in the browser, which drops the text typed into the old one.</summary>
    public async Task<object?> Identity(string selector) => (await renderer.FindAsync(id, selector, null)).Key;

    /// <summary>Whether the page keeps a click on this element from also reaching the elements around it.</summary>
    public async Task<bool> StopsClick(string selector) =>
        (await renderer.FindAsync(id, selector, null)).Attributes.GetValueOrDefault("__internal_stopPropagation_onclick") is true;

    /// <summary>The rendered component itself, for its public methods that the page's JavaScript calls.</summary>
    public Task<T> Component<T>() where T : IComponent => renderer.ComponentAsync<T>(id);

    /// <summary>How often the shown components of this type were drawn, to rule out needless work.</summary>
    public Task<int> Renders<T>() where T : IComponent => renderer.RendersAsync<T>(id);

    /// <summary>Waits for a text that an update in the background brings.</summary>
    public async Task<string> Until(string text)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (true)
        {
            var html = await Html();
            if (html.Contains(text, StringComparison.Ordinal)) return html;
            if (timeout.IsCancellationRequested) throw new TimeoutException($"The view never showed '{text}'.");
            await Task.Delay(20);
        }
    }

    /// <summary>Changes something outside the view on the UI thread and returns what the view shows afterwards.</summary>
    public async Task<string> Run(Action action)
    {
        await renderer.RunAsync(action);
        return await Html();
    }

    public async Task<string> Set(params (string Name, object? Value)[] parameters)
    {
        await renderer.SetAsync(id, parameters);
        return await Html();
    }

    private async Task<string> Fire(string selector, string? text, string name, EventArgs args, bool first = false)
    {
        await renderer.FireAsync(id, selector, text, first, name, args);
        return await Html();
    }
}
#pragma warning restore BL0006
