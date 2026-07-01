using System;
using System.Diagnostics;

namespace HardwareMonitor
{
    public static class StartupManager
    {
        private const string TaskName = "HardwareMonitorStartup";

        public static void SetStartup(bool enable)
        {
            try
            {
                string? exePath = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exePath)) return;

                if (enable)
                {
                    // 创建/覆盖计划任务：登录时以最高权限运行当前可执行文件
                    // schtasks /create /tn "HardwareMonitorStartup" /tr "\"path\" --startup" /sc onlogon /rl highest /f
                    string arguments = $"/create /tn \"{TaskName}\" /tr \"\\\"{exePath}\\\" --startup\" /sc onlogon /rl highest /f";
                    RunSchtasks(arguments);
                }
                else
                {
                    // 删除计划任务
                    // schtasks /delete /tn "HardwareMonitorStartup" /f
                    string arguments = $"/delete /tn \"{TaskName}\" /f";
                    RunSchtasks(arguments);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to set startup task: {ex.Message}");
            }
        }

        private static void RunSchtasks(string arguments)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = arguments,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                using var process = Process.Start(psi);
                if (process != null)
                {
                    process.WaitForExit();
                    string output = process.StandardOutput.ReadToEnd();
                    string error = process.StandardError.ReadToEnd();
                    Debug.WriteLine($"schtasks output: {output}");
                    if (!string.IsNullOrEmpty(error))
                    {
                        Debug.WriteLine($"schtasks error: {error}");
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error running schtasks: {ex.Message}");
            }
        }
    }
}
