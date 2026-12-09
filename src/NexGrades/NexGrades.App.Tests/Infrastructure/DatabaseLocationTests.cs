using System.IO;
using NexGrades.App.Infrastructure;

namespace NexGrades.App.Tests.Infrastructure;

public sealed class DatabaseLocationTests
{
    [Fact]
    public void FilePath_ReturnsTheFullPath_ForAPlainPath()
    {
        var path = Path.Combine(Path.GetTempPath(), "nexgrades-location", "app.db");

        Assert.Equal(path, new DatabaseLocation($"Data Source={path}", IsOverride: false).FilePath);
    }

    [Fact]
    public void FilePath_ReturnsAFullPath_ForARelativePath()
    {
        Assert.Equal(Path.GetFullPath("relative.db"), new DatabaseLocation("Data Source=relative.db", IsOverride: true).FilePath);
    }

    [Theory]
    [InlineData("Data Source=:memory:")]
    [InlineData("Data Source=shared;Mode=Memory")]
    [InlineData("Data Source=file:app.db?mode=memory&cache=shared")]
    [InlineData("Data Source=")]
    public void FilePath_ReturnsNull_ForNonFileDataSources(string connectionString)
    {
        Assert.Null(new DatabaseLocation(connectionString, IsOverride: true).FilePath);
    }
}
