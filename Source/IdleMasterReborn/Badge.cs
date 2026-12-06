using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using HtmlAgilityPack;
using IdleMasterReborn.Properties;

namespace IdleMasterReborn
{
    public class Badge
    {
        public double AveragePrice { get; set; }

        public int AppId { get; set; }

        public string Name { get; set; }

        public string StringId
        {
            get { return AppId.ToString(); }
            set
            {
                int parsed;
                AppId = !string.IsNullOrWhiteSpace(value) && int.TryParse(value, out parsed) ? parsed : 0;
            }
        }

        public int RemainingCard { get; set; }

        public double HoursPlayed { get; set; }


        private Process idleProcess;

        public bool InIdle
        {
            get
            {
                try { return idleProcess != null && !idleProcess.HasExited; }
                catch { return false; }
            }
        }

        public bool WasStarted { get; private set; }

        public int FailedLaunchCount { get; set; }

        public Process Idle()
        {
            if (InIdle)
                return idleProcess;

            if (idleProcess != null)
            {
                try { idleProcess.Dispose(); }
                catch { }
                idleProcess = null;
            }

            WasStarted = true;
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            idleProcess = Process.Start(new ProcessStartInfo(Path.Combine(baseDir, "steam-idle.exe"), AppId.ToString())
            {
                WorkingDirectory = baseDir,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            return idleProcess;
        }

        public void StopIdle()
        {
            WasStarted = false;
            try
            {
                if (InIdle)
                    idleProcess.Kill();
            }
            catch
            {
            }
            finally
            {
                if (idleProcess != null)
                {
                    try { idleProcess.Dispose(); }
                    catch { }
                    idleProcess = null;
                }
            }
        }

        public async Task<bool> CanCardDrops()
        {
            try
            {
                var document = new HtmlDocument();
                var response = await CookieClient.GetHttpAsync(Settings.Default.myProfileURL + "/gamecards/" + StringId);
                // Response should be empty. User should be unauthorised.
                if (string.IsNullOrEmpty(response))
                {
                    return false;
                }
                document.LoadHtml(response);

                var hoursNode = document.DocumentNode.SelectSingleNode("//div[@class=\"badge_title_stats_playtime\"]");
                if (hoursNode == null)
                {
                    return false;
                }

                var hours = Regex.Match(hoursNode.InnerText, @"[0-9\.,]+").Value;

                var cardNode = hoursNode.ParentNode.SelectSingleNode(".//span[@class=\"progress_info_bold\"]");
                var cards = cardNode == null ? string.Empty : Regex.Match(cardNode.InnerText, @"[0-9]+").Value;

                UpdateStats(cards, hours);
                return RemainingCard != 0;
            }
            catch (Exception ex)
            {
                Logger.Exception(ex, "Badge -> CanCardDrops, for id = " + AppId);
            }
            return false;
        }

        public void UpdateStats(string remaining, string hours)
        {
            int parsedRemaining;
            RemainingCard = !string.IsNullOrWhiteSpace(remaining) && int.TryParse(remaining, out parsedRemaining) ? parsedRemaining : 0;

            double parsedHours = 0;
            if (!string.IsNullOrWhiteSpace(hours))
            {
                string normalized = hours.Trim();
                if (normalized.Contains(",") && !normalized.Contains("."))
                {
                    normalized = normalized.Replace(",", ".");
                }
                else
                {
                    normalized = normalized.Replace(",", string.Empty);
                }

                double.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out parsedHours);
            }
            HoursPlayed = parsedHours;
        }

        public override bool Equals(object obj)
        {
            var badge = obj as Badge;
            return badge != null && Equals(AppId, badge.AppId);
        }

        public override int GetHashCode()
        {
            return AppId.GetHashCode();
        }

        public override string ToString()
        {
            return string.IsNullOrWhiteSpace(Name) ? StringId : Name;
        }

        public Badge(string id, string name, string remaining, string hours)
          : this()
        {
            StringId = id;
            Name = name;
            UpdateStats(remaining, hours);
        }

        // CONSTRUCTOR
        public Badge()
        { }
    }
}
