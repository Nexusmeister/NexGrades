using System.Text;
using System.Windows.Automation;
using NexGrades.UiTests.Harness;

namespace NexGrades.UiTests;

public class ProbeTests
{
    [UiTheory]
    [InlineData("0")]
    [InlineData("1")]
    public void Probe(string plain)
    {
        Environment.SetEnvironmentVariable("NEXGRADES_PROBE_PLAIN", plain);
        var report = new StringBuilder("PROBE plain=").AppendLine(plain);
        try
        {
            AppSession.Run("probe" + plain, AppVariant.Default, onboarding: false, app =>
            {
                foreach (var (name, key, extended) in new (string, byte, bool)[] { ("down", 0x28, false), ("downExt", 0x28, true), ("upExt", 0x26, true), ("tab", 0x09, false), ("enter", 0x0D, false), ("space", 0x20, false) })
                {
                    app.Element("Nav.Students").SetFocus();
                    Thread.Sleep(700);
                    var before = Describe();
                    NativeMethods.PressKey(key, extended);
                    Thread.Sleep(1500);
                    _ = report.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"PROBE {name}: {before} -> {Describe()} grid={app.Has("Students.Grid")}");
                }
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("NEXGRADES_PROBE_PLAIN", null);
        }

        Assert.Fail(report.ToString());
    }

    private static string Describe()
    {
        var focused = AutomationElement.FocusedElement.Current;
        return $"[{focused.ProcessId}|{focused.ControlType.ProgrammaticName}|{focused.AutomationId}|{focused.Name}|{focused.ClassName}]";
    }
}
