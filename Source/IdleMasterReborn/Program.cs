using System;
using System.Configuration;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace IdleMasterReborn
{
    static class Program
    {
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main()
        {
            bool createdNew;
            using (var mutex = new Mutex(true, "IdleMasterReborn_SingleInstance_Mutex", out createdNew))
            {
                if (!createdNew)
                {
                    return;
                }

                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;

                Application.ThreadException += (o, a) => Logger.Exception(a.Exception);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                MigrateLegacyUserConfig();
                MigrateMovedUserConfig();

                Application.Run(new frmMain());
            }
        }

        private static void MigrateLegacyUserConfig()
        {
            try
            {
                string appDataDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "IdleMasterReborn");
                if (!Directory.Exists(appDataDir))
                    return;

                foreach (string configPath in Directory.GetFiles(appDataDir, "user.config", SearchOption.AllDirectories))
                {
                    string content = File.ReadAllText(configPath, Encoding.UTF8);
                    if (content.Contains("IdleMasterExtended.Properties.Settings"))
                    {
                        content = content.Replace("IdleMasterExtended.Properties.Settings", "IdleMasterReborn.Properties.Settings");
                        File.WriteAllText(configPath, content, new UTF8Encoding(false));
                    }
                }
            }
            catch
            {
            }
        }

        private static void MigrateMovedUserConfig()
        {
            try
            {
                string currentConfigPath = ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.PerUserRoamingAndLocal).FilePath;
                if (string.IsNullOrWhiteSpace(currentConfigPath) || File.Exists(currentConfigPath))
                    return;

                string appDataDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "IdleMasterReborn");
                if (!Directory.Exists(appDataDir))
                    return;

                var latestConfig = Directory.GetFiles(appDataDir, "user.config", SearchOption.AllDirectories)
                    .Where(p => !string.Equals(p, currentConfigPath, StringComparison.OrdinalIgnoreCase))
                    .Select(p => new FileInfo(p))
                    .Where(fi => fi.Length > 0)
                    .OrderByDescending(fi => fi.LastWriteTimeUtc)
                    .FirstOrDefault();

                if (latestConfig == null)
                    return;

                string targetDir = Path.GetDirectoryName(currentConfigPath);
                if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
                {
                    Directory.CreateDirectory(targetDir);
                }

                File.Copy(latestConfig.FullName, currentConfigPath, false);
            }
            catch
            {
            }
        }
    }
}
