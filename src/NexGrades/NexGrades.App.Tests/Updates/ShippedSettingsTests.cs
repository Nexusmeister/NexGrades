using System.IO;
using Microsoft.Extensions.Configuration;
using NexGrades.App.Updates;

namespace NexGrades.App.Tests.Updates;

public class ShippedSettingsTests
{
    [Fact]
    public void ShippedAppSettings_HaveEmptyUpdateSourceOverride()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        Assert.True(File.Exists(path), "The App's appsettings.json must be copied to the output folder.");
        var configuration = new ConfigurationBuilder().AddJsonFile(path).Build();

        var options = configuration.GetSection(UpdateFeedOptions.SectionName).Get<UpdateFeedOptions>();

        Assert.NotNull(options);
        Assert.True(string.IsNullOrEmpty(options.SourceOverride), "Shipped builds must not point updates at a custom source.");
        Assert.False(string.IsNullOrWhiteSpace(options.Repository));
    }
}
