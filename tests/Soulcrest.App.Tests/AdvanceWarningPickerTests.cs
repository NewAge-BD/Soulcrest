using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Soulcrest.App.Components;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class AdvanceWarningPickerTests
{
    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task PresetsCustomValuesAndPauseUseIndependentSelections(string language)
    {
        var oldLanguage = UiText.Language;
        UiText.Language = language;
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            await using var provider = services.BuildServiceProvider();
            await using var renderer = new ViewRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
            var selection = new AdvanceWarningPicker.Selection(true, [900, 300]);
            var changes = 0;
            var view = await renderer.RenderAsync<AdvanceWarningPicker>((nameof(AdvanceWarningPicker.Values), selection.Values),
                (nameof(AdvanceWarningPicker.Seconds), true),
                (nameof(AdvanceWarningPicker.Changed), EventCallback.Factory.Create<AdvanceWarningPicker.Selection>(this, value => { selection = value; changes++; })));
            async Task Click(string selector, string? text = null)
            {
                await view.Click(selector, text);
                await view.Set((nameof(AdvanceWarningPicker.Values), selection.Values), (nameof(AdvanceWarningPicker.Enabled), selection.Enabled));
            }
            async Task<string> Add(string value)
            {
                await view.Input("input[type='number']", value);
                await Click(".advance-warning-input button");
                return await view.Html();
            }
            string Chip(int seconds) => UiText.F("{0} Sek. vorher", seconds) + " ×";

            await Click("[data-warning-value='600']");
            Assert.Equal(new[] { 900, 600, 300 }, selection.Values);
            await Click("[data-warning-value='300']");
            Assert.Equal(new[] { 900, 600 }, selection.Values);
            await Click("button", UiText.T("Aus"));
            Assert.False(selection.Enabled);
            Assert.Equal(new[] { 900, 600 }, selection.Values);
            await Click("[data-warning-value='600']"); // The first click only resumes the kept selection.
            Assert.True(selection.Enabled);
            Assert.Equal(new[] { 900, 600 }, selection.Values);

            await Click(".event-reminder-custom");
            await Add("147");
            Assert.Equal(new[] { 900, 600, 147 }, selection.Values);
            await Add("91");
            Assert.Equal(new[] { 900, 600, 147, 91 }, selection.Values);
            await Add("147");
            Assert.Equal(4, selection.Values.Length);
            var before = changes;
            foreach (var invalid in new[] { "3601", "0", "abc" }) Assert.Contains("role=\"alert\"", await Add(invalid));
            Assert.Equal(before, changes);
            await Click(".advance-warning-values button", Chip(147));
            Assert.Equal(new[] { 900, 600, 91 }, selection.Values);
            await Click(".advance-warning-values button", Chip(91));
            Assert.Equal(new[] { 900, 600 }, selection.Values);

            Assert.False(await view.IsDisabled("[data-warning-value='120']"));
            await view.Set((nameof(AdvanceWarningPicker.Disabled), true));
            Assert.True(await view.IsDisabled("[data-warning-value='120']"));
            Assert.True(await view.IsDisabled(".advance-warning-input button"));
        }
        finally { UiText.Language = oldLanguage; }
    }
}
