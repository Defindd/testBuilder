using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string baseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
        string dataDir = Path.Combine(baseDir, "data");
        string tempDir = Path.Combine(dataDir, "temp");
        string bundleDir = Path.Combine(dataDir, "bundle");

        try
        {
            Directory.CreateDirectory(tempDir);
            Directory.CreateDirectory(bundleDir);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "Не удалось подготовить каталог данных Test Builder:" + Environment.NewLine + ex.Message,
                "Test Builder",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return 1;
        }

        Environment.SetEnvironmentVariable("TEMP", tempDir);
        Environment.SetEnvironmentVariable("TMP", tempDir);
        Environment.SetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR", bundleDir);

        string payload = Path.Combine(Path.Combine(baseDir, "app"), "TestBuilder.UI.exe");
        if (!File.Exists(payload))
        {
            MessageBox.Show(
                "Не найден основной файл приложения:" + Environment.NewLine + payload,
                "Test Builder",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return 1;
        }

        try
        {
            ProcessStartInfo startInfo = new ProcessStartInfo();
            startInfo.FileName = payload;
            startInfo.WorkingDirectory = baseDir;
            startInfo.UseShellExecute = true;
            if (args != null && args.Length > 0)
            {
                startInfo.Arguments = BuildArguments(args);
            }

            Process.Start(startInfo);
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "Не удалось запустить Test Builder:" + Environment.NewLine + ex.Message,
                "Test Builder",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return 1;
        }
    }

    private static string BuildArguments(string[] args)
    {
        StringBuilder builder = new StringBuilder();
        for (int i = 0; i < args.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(' ');
            }

            builder.Append('"');
            builder.Append(args[i].Replace("\"", "\\\""));
            builder.Append('"');
        }

        return builder.ToString();
    }
}
