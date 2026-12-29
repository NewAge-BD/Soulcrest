using System.Reflection;
using System.Reflection.Emit;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class TestBuildTests
{
    [Fact]
    public void AnOrdinaryBuildIsNeverATestVersion()
    {
        Assert.False(AppPaths.IsTestBuild);
        Assert.Equal("Soulcrest", AppPaths.DataFolderName(AppPaths.IsTestBuild));
    }

    [Theory]
    [InlineData("SoulcrestTestBuild", "true", true)]
    [InlineData("SoulcrestTestBuild", "false", false)]
    [InlineData("Other", "true", false)]
    public void OnlyTheBuildMarkMakesATestVersion(string key, string value, bool expected)
    {
        var constructor = typeof(AssemblyMetadataAttribute).GetConstructor([typeof(string), typeof(string)])!;
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Synthetic"), AssemblyBuilderAccess.Run,
            [new CustomAttributeBuilder(constructor, [key, value])]);
        Assert.Equal(expected, AppPaths.IsMarkedTestBuild(assembly));
    }

    [Fact]
    public void ATestVersionKeepsItsOwnData() =>
        Assert.NotEqual(AppPaths.DataFolderName(false), AppPaths.DataFolderName(true));
}
