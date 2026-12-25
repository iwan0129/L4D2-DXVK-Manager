using System.IO;
using LAAPatcher.Core.Game;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LAAPatcher.Desktop.Tests;

[TestClass]
public class SteamLaunchOptionsTests
{
    [TestMethod]
    public void Read_ReturnsLaunchOptions_ForMatchingAppNode()
    {
        string install = CreateInstall("-novid -nojoy +mat_motion_blur_percent_of_screen_max 0");
        string? result = SteamLaunchOptions.Read(install, 550);
        Assert.AreEqual("-novid -nojoy +mat_motion_blur_percent_of_screen_max 0", result);
    }

    [TestMethod]
    public void Read_ReturnsNull_WhenAppNodeAbsent()
    {
        string install = CreateInstall("-novid");
        Assert.IsNull(SteamLaunchOptions.Read(install, 730));
    }

    [TestMethod]
    public void Read_IgnoresLaunchOptions_OtherApps()
    {
        string install = Path.Combine(Path.GetTempPath(), "laa-steam-" + Guid.NewGuid().ToString("N"));
        string userConfig = Path.Combine(install, "userdata", "123", "config");
        Directory.CreateDirectory(userConfig);
        File.WriteAllText(Path.Combine(userConfig, "localconfig.vdf"), """
            "userdata"
            {
            	"76561198000000000"
            	{
            		"Store"
            		{
            			"730"
            			{
            				"LaunchOptions"		"-full"
            			}
            		}
            	}
            }
            """);

        Assert.IsNull(SteamLaunchOptions.Read(install, 550));
    }

    private static string CreateInstall(string launchOptions)
    {
        string install = Path.Combine(Path.GetTempPath(), "laa-steam-" + Guid.NewGuid().ToString("N"));
        string userConfig = Path.Combine(install, "userdata", "123", "config");
        Directory.CreateDirectory(userConfig);
        File.WriteAllText(Path.Combine(userConfig, "localconfig.vdf"), $$"""
            "userdata"
            {
            	"76561198000000000"
            	{
            		"LocalConfig"
            		{
            			"550"
            			{
            				"CustomInstallFolder"		"D:\\SteamLibrary"
            				"LaunchOptions"		"{{launchOptions}}"
            			}
            			"440"
            			{
            				"LaunchOptions"		"-dxlevel 95"
            			}
            		}
            	}
            }
            """);
        return install;
    }
}