using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IdleMasterReborn.Properties;
using Steamworks;
using HtmlDocument = HtmlAgilityPack.HtmlDocument;
using System.Globalization;
using System.Security.Principal;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace IdleMasterReborn
{
    public partial class frmMain : Form
    {
        private Statistics statistics = new Statistics();
        private string _latestReleaseUrl = UpdateChecker.ReleasesUrl;
        private string _lastAccountMismatchKey = "";
        private bool _showingAccountMismatchDialog = false;
        private bool _wasAccountMismatch = false;
        private int _idleSessionVersion = 0;
        public List<Badge> AllBadges { get; set; }

        public IEnumerable<Badge> CanIdleBadges
        {
            get
            {
                if (Settings.Default.IdlingModeTargetHours)
                {
                    return AllBadges.Where(b => b.HoursPlayed < Settings.Default.TargetHours);
                }
                return AllBadges.Where(b => b.RemainingCard != 0).Where(b => (!Settings.Default.IdleOnlyPlayed) || (b.HoursPlayed) > 0.0);
            }
        }

        public bool IsCookieReady;
        public bool IsSteamReady;
        public int MaxSimultanousCards = 30;
        public int TimeLeft = 900;
        public int TimeSet = 300;
        public int RetryCount = 0;
        public int ReloadCount = 0;
        public int CardsRemaining { get { return (Settings.Default.IdlingModeTargetHours || Settings.Default.IdlingModeWhitelist) ? 0 : CanIdleBadges.Sum(b => b.RemainingCard); } }
        public int GamesRemaining { get { return CanIdleBadges.Count(); } }
        public Badge CurrentBadge;

        private bool IsCurrentThemeCustom;
        private bool IsCurrentIconsWhite;
        private int _lastNormalHeight;
        private int _gamesSortColumn = 0;
        private bool _gamesSortAscending = true;
        private ContextMenuStrip trayMenu;

        public frmMain()
        {
            InitializeComponent();
            AllBadges = new List<Badge>();
            GamesState.ColumnClick += GamesState_ColumnClick;
            WindowPositionManager.Attach(this);
        }

        #region BADGES
        private string GetLoadingStatusText()
        {
            if (Settings.Default.IdlingModeTargetHours || Settings.Default.IdlingModeWhitelist)
                return localization.strings.library_loading;

            return localization.strings.reading_badge_page + ", " + localization.strings.please_wait;
        }

        public async Task LoadBadgesAsync()
        {
            picReadingPage.Visible = true;

            if (Settings.Default.IdlingModeTargetHours)
            {
                AllBadges.Clear();
                var games = await SteamLibrary.GetOwnedGamesAsync();
                bool onlySelected = Settings.Default.IdlingModeWhitelist;
                foreach (var game in games.OrderByDescending(g => g.HoursPlayed).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    if (onlySelected && !Settings.Default.whitelist.Contains(game.AppId.ToString()))
                    {
                        continue;
                    }

                    if (game.HoursPlayed < Settings.Default.TargetHours
                        && !Settings.Default.blacklist.Contains(game.AppId.ToString())
                        && !AllBadges.Any(badge => badge.AppId.Equals(game.AppId)))
                    {
                        AllBadges.Add(new Badge(game.AppId.ToString(), game.Name, "-1", game.HoursPlayed.ToString(CultureInfo.InvariantCulture)));
                    }
                }
            }
            else if (Settings.Default.IdlingModeWhitelist)
            {
                AllBadges.Clear();
                if (SteamLibrary.CachedGames.Count == 0)
                {
                    await SteamLibrary.GetOwnedGamesAsync();
                }

                foreach (var whitelistID in Settings.Default.whitelist)
                {
                    int applicationID;
                    if (int.TryParse(whitelistID, out applicationID)
                        && !AllBadges.Any(badge => badge.AppId.Equals(applicationID)))
                    {
                        OwnedGame cachedGame;
                        if (SteamLibrary.CachedGames.TryGetValue(applicationID, out cachedGame))
                        {
                            AllBadges.Add(new Badge(whitelistID, cachedGame.Name, "-1", cachedGame.HoursPlayed.ToString(CultureInfo.InvariantCulture)));
                        }
                        else
                        {
                            AllBadges.Add(new Badge(whitelistID, "App ID: " + whitelistID, "-1", "0"));
                        }
                    }
                }
            }
            else
            {
                try
                {
                    HtmlDocument htmlDocument;
                    int totalBadgePages = 1;

                    for (var currentBadgePage = 1; currentBadgePage <= totalBadgePages; currentBadgePage++)
                    {
                        htmlDocument = await GetBadgePageAsync(currentBadgePage);
                        if (currentBadgePage == 1)
                        {
                            totalBadgePages = ExtractTotalBadgePages(htmlDocument);
                        }

                        lblDrops.Text = string.Format(localization.strings.reading_badge_page + " {0}/{1}, " + localization.strings.please_wait, currentBadgePage, totalBadgePages);
                        ProcessBadgesOnPage(htmlDocument);
                    }
                }
                catch (Exception ex)
                {
                    Logger.Exception(ex, "Badge -> LoadBadgesAsync, for profile = " + Settings.Default.myProfileURL);
                    ResetFormDesign();
                    ReloadCount = 1;
                    tmrBadgeReload.Enabled = true;
                    return;
                }
            }

            ResetRetryCountAndUpdateApplicationState();
        }

        private async Task<HtmlDocument> GetBadgePageAsync(int pageNumber)
        {
            var document = new HtmlDocument();
            var profileLink = Settings.Default.myProfileURL + "/badges";
            var pageURL = string.Format("{0}/?p={1}", profileLink, pageNumber);
            var response = await CookieClient.GetHttpAsync(pageURL);
            CheckIfResponseIsNullWithRetryCount(response);
            document.LoadHtml(response);

            return document;
        }

        private static int ExtractTotalBadgePages(HtmlDocument document)
        {
            // If user is authenticated, check page count. If user is not authenticated, pages are different.
            var pages = new List<string>() { "?p=1" };
            var pageNodes = document.DocumentNode.SelectNodes("//a[@class=\"pagelink\"]");
            if (pageNodes != null)
            {
                pages.AddRange(pageNodes.Select(p => p.Attributes["href"].Value).Distinct());
                pages = pages.Distinct().ToList();
            }

            string lastpage = pages.Last().ToString().Replace("?p=", "");
            int pagesCount;
            return int.TryParse(lastpage, out pagesCount) && pagesCount > 0 ? pagesCount : 1;
        }
        public void SortBadges(string method)
        {
            lblDrops.Text = localization.strings.sorting_results;
            switch (method)
            {
                case "mostcards":
                    AllBadges = AllBadges.OrderByDescending(b => b.RemainingCard).ToList();
                    break;
                case "leastcards":
                    AllBadges = AllBadges.OrderBy(b => b.RemainingCard).ToList();
                    break;
                default:
                    return;
            }
        }

        private void CheckIfResponseIsNullWithRetryCount(string response)
        {
            // Response should be empty. User should be unauthorised.
            if (string.IsNullOrEmpty(response))
            {
                RetryCount++;
                if (RetryCount == 18)
                {
                    ResetClientStatus();
                    return;
                }
                throw new Exception("Response is null or empty. Added (+1) to RetryCount");
            }
        }
        
        /// <summary>
        /// Processes all badges on page
        /// </summary>
        /// <param name="document">HTML document (1 page) from x</param>
        private void ProcessBadgesOnPage(HtmlDocument document)
        {
            var badgeNodes = document.DocumentNode.SelectNodes("//div[@class=\"badge_row is_link\"]");
            if (badgeNodes == null)
            {
                return;
            }

            foreach (var badge in badgeNodes)
            {
                var appIdNode = badge.SelectSingleNode(".//a[@class=\"badge_row_overlay\"]").Attributes["href"].Value;
                var appid = Regex.Match(appIdNode, @"gamecards/(\d+)/").Groups[1].Value;

                if (string.IsNullOrWhiteSpace(appid) || Settings.Default.blacklist.Contains(appid) || appid == "368020" || appid == "335590" || appIdNode.Contains("border=1"))
                {
                    continue;
                }

                var hoursNode = badge.SelectSingleNode(".//div[@class=\"badge_title_stats_playtime\"]");
                var hours = hoursNode == null ? string.Empty : Regex.Match(hoursNode.InnerText, @"[0-9\.,]+").Value;

                var nameNode = badge.SelectSingleNode(".//div[@class=\"badge_title\"]");
                var name = WebUtility.HtmlDecode(nameNode.FirstChild.InnerText).Trim();

                var cardNode = badge.SelectSingleNode(".//span[@class=\"progress_info_bold\"]");
                var cards = cardNode == null ? string.Empty : Regex.Match(cardNode.InnerText, @"[0-9]+").Value;

                var badgeInMemory = AllBadges.FirstOrDefault(b => b.StringId == appid);

                if (badgeInMemory != null)
                {
                    badgeInMemory.UpdateStats(cards, hours);
                }
                else
                {
                    AllBadges.Add(new Badge(appid, name, cards, hours));
                }
            }
        }

        public async Task CheckCardDrops(Badge badge)
        {
            if (!await badge.CanCardDrops())
                NextIdle();
            else
            {
                // Resets the clock based on the number of remaining drops
                TimeLeft = badge.RemainingCard == 1 ? 300 : 900;
            }

            lblCurrentRemaining.Text = badge.RemainingCard == -1 ? "" : badge.RemainingCard + " " + localization.strings.card_drops_remaining;
            lblHoursPlayed.Text = badge.HoursPlayed + " " + localization.strings.hrs_on_record;
            LayoutMainControls();
            UpdateStateInfo();
        }

        private void ResetRetryCountAndUpdateApplicationState()
        {
            RetryCount = 0;
            SortBadges(Settings.Default.sort);

            picReadingPage.Visible = false;
            UpdateStateInfo();

            if (Settings.Default.IdlingModeTargetHours ? !CanIdleBadges.Any() : CardsRemaining == 0)
            {
                IdleComplete();
            }
        }
        #endregion

        #region IDLING
        private void StartIdle()
        {
            // Kill all existing processes before starting any new ones
            // This prevents rogue processes from interfering with idling time and slowing card drops
            try
            {
                String username = WindowsIdentity.GetCurrent().Name;
                foreach (var process in Process.GetProcessesByName("steam-idle"))
                {
                    using (process)
                    using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("Select * From Win32_Process Where ProcessID = " + process.Id))
                    using (ManagementObjectCollection processList = searcher.Get())
                    {
                        foreach (ManagementObject obj in processList)
                        {
                            using (obj)
                            {
                                string[] argList = new string[] { string.Empty, string.Empty };
                                int returnVal = Convert.ToInt32(obj.InvokeMethod("GetOwner", argList));
                                if (returnVal == 0)
                                {
                                    if (argList[1] + "\\" + argList[0] == username)
                                    {
                                        process.Kill();
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Exception(ex, "frmMain -> StartIdle -> The attempt to kill rogue processes resulted in an exception.");
            }

            // Check if user is authenticated and if any badge left to idle
            // There should be check for IsCookieReady, but property is set in timer tick, so it could take some time to be set.
            if (string.IsNullOrWhiteSpace(Settings.Default.sessionid) || !IsSteamReady)
            {
                ResetClientStatus();
            }
            else
            {
                if (ReloadCount != 0)
                {
                    return;
                }

                if (CanIdleBadges.Any())
                {
                    EnableCardDropCheckTimer();
                    statistics.setRemainingCards((uint)CardsRemaining);
                    tmrStatistics.Enabled = true;
                    tmrStatistics.Start();

                    if (Settings.Default.IdlingModeTargetHours)
                    {
                        if (CanIdleBadges.Count() == 1)
                        {
                            StartSoloIdle(CanIdleBadges.First());
                        }
                        else
                        {
                            StartMultipleIdle();
                        }
                        TimeLeft = 120;
                    }
                    else if (Settings.Default.IdlingModeWhitelist)
                    {
                        if (CanIdleBadges.Count() == 1)
                        {
                            StartSoloIdle(CanIdleBadges.First());
                        }
                        else
                        {
                            StartMultipleIdle();
                        }
                        DisableCardDropCheckTimer();
                    }
                    else if (Settings.Default.OnlyOneGameIdle)
                    {
                        StartSoloIdle(CanIdleBadges.First());
                    }
                    else
                    {
                        if (Settings.Default.OneThenMany)
                        {
                            var multi = CanIdleBadges.Where(b => b.HoursPlayed >= 2);

                            if (multi.Count() >= 1)
                                StartSoloIdle(multi.First());
                            else
                                StartMultipleIdle();
                        }
                        else
                        {
                            var multi = CanIdleBadges.Where(b => (b.HoursPlayed < 2 || Settings.Default.fastMode));

                            if (multi.Count() >= 2)
                            {
                                if (Settings.Default.fastMode)
                                    StartMultipleIdleFastMode();
                                else
                                    StartMultipleIdle();
                            }
                            else
                            {
                                StartSoloIdle(CanIdleBadges.First());
                            }
                        }


                    }
                }
                else
                {
                    IdleComplete();
                }

                UpdateStateInfo();
            }
        }

        public void BeginNewIdleSession()
        {
            _idleSessionVersion++;
            tmrReadyToGo.Enabled = false;
            tmrStartNext.Enabled = false;
            StopIdle();
        }

        private void LayoutMainControls()
        {
            picApp.Left = Math.Max(15, (ClientSize.Width - picApp.Width) / 2);
            lblHoursPlayed.Left = picApp.Left;

            int rightEdge = GamesState.Visible ? GamesState.Right : picApp.Right;
            rightEdge = Math.Min(rightEdge, ClientSize.Width - 15);
            lblCurrentRemaining.Left = Math.Max(15, rightEdge - lblCurrentRemaining.Width);

            lblGameName.Location = new Point(lblCurrentStatus.Right + 4, lblCurrentStatus.Top);
            int maxWidth = btnPause.Left - lblGameName.Left - 6;
            if (maxWidth > 40)
            {
                lblGameName.MaximumSize = new Size(maxWidth, lblCurrentStatus.Height + 6);
            }
            lblGameName.BringToFront();
            UpdateStopHourBoostLink();
        }

        private void UpdateStopHourBoostLink()
        {
            bool active = (Settings.Default.IdlingModeTargetHours || Settings.Default.IdlingModeWhitelist)
                && !picReadingPage.Visible
                && lblIdle.Visible;
            lnkStopHourBoost.Visible = active;
            if (!active)
                return;

            string raw = localization.strings.stop_hour_boost ?? "Stop Hour Boost";
            int parenIdx = raw.IndexOf(" (", StringComparison.Ordinal);
            string shortText = parenIdx > 0 ? raw.Substring(0, parenIdx).Trim() : raw.Trim();
            lnkStopHourBoost.Text = "(" + shortText + ")";

            int left = lblDrops.Visible ? lblDrops.Right + 10 : 31;
            int maxLeft = Math.Max(31, ClientSize.Width - lnkStopHourBoost.Width - 15);
            if (left > maxLeft)
                left = maxLeft;

            lnkStopHourBoost.Location = new Point(left, lblDrops.Top);
            lnkStopHourBoost.BringToFront();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Normal)
            {
                LayoutMainControls();
            }
        }

        public void StopIdle()
        {
            try
            {
                lblGameName.Visible = false;
                picApp.Image = null;
                picApp.Visible = false;
                GamesState.Visible = false;
                btnPause.Visible = false;
                btnSkip.Visible = false;
                lblCurrentStatus.Text = localization.strings.not_ingame;
                lblHoursPlayed.Visible = false;
                picIdleStatus.Visible = false;

                // Stop the card drop check timer
                DisableCardDropCheckTimer();

                // Stop the statistics timer
                tmrStatistics.Stop();

                // Hide the status bar
                ssFooter.Visible = false;

                // Resize the form
                SetFormHeight(2.000);

                // Kill the idling process
                foreach (var badge in AllBadges.Where(b => b.InIdle))
                    badge.StopIdle();
            }
            catch (Exception ex)
            {
                Logger.Exception(ex, "frmMain -> StopIdle -> An attempt to stop the idling processes resulted in an exception.");
            }
        }

        private void NextIdle()
        {
            // Stop idling the current game
            StopIdle();

            // Check if user is authenticated and if any badge left to idle
            // There should be check for IsCookieReady, but property is set in timer tick, so it could take some time to be set.
            if (string.IsNullOrWhiteSpace(Settings.Default.sessionid) || !IsSteamReady)
            {
                ResetClientStatus();
            }
            else
            {
                if (CanIdleBadges.Any())
                {
                    // Give the user notification that the next game will start soon
                    lblCurrentStatus.Text = localization.strings.loading_next;

                    // Make a short but random amount of time pass
                    var rand = new Random();
                    var wait = rand.Next(3, 9);
                    wait = wait * 1000;

                    tmrStartNext.Interval = wait;
                    tmrStartNext.Enabled = true;

                    UpdateStateInfo();
                }
                else
                {
                    IdleComplete();
                }
            }
        }

        public void StartSoloIdle(Badge badge)
        {
            // Set the currentAppID value
            CurrentBadge = badge;

            // Place user "In game" for card drops
            CurrentBadge.Idle();

            // Update game name
            lblGameName.Visible = true;
            lblGameName.Text = CurrentBadge.Name;

            GamesState.Visible = false;
            gameToolStripMenuItem.Enabled = true;
            blacklistCurrentGameToolStripMenuItem.Enabled = true;

            // Update game image
            try
            {
                picApp.Load("https://cdn.akamai.steamstatic.com/steam/apps/" + CurrentBadge.StringId + "/header_292x136.jpg");
                picApp.Visible = true;
            }
            catch (Exception ex)
            {
                Logger.Exception(ex, "frmMain -> StartIdle -> load pic, for id = " + CurrentBadge.AppId);
            }

            // Update label controls
            lblCurrentRemaining.Text = badge.RemainingCard == -1 ? "" : CurrentBadge.RemainingCard + " " + localization.strings.card_drops_remaining;
            lblCurrentStatus.Text = localization.strings.currently_ingame;
            lblHoursPlayed.Visible = !Settings.Default.IdlingModeWhitelist || Settings.Default.IdlingModeTargetHours;
            lblHoursPlayed.Text = CurrentBadge.HoursPlayed + " " + localization.strings.hrs_on_record;

            // Show the footer
            ssFooter.Visible = true;

            // Start the animated "working" gif
            picIdleStatus.Visible = true; // Settings.Default.customTheme ? Resources.imgSpinInv : Resources.imgSpin;

            // Start the timer that will check if drops remain
            EnableCardDropCheckTimer();

            // Reset the timer
            TimeLeft = CurrentBadge.RemainingCard == 1 ? 300 : 900;

            // Set the correct buttons on the form for pause / resume
            ShowInterruptiveButtons();

            SetFormHeight(3.9);
            LayoutMainControls();
        }

        public void StartMultipleIdle()
        {
            // Start the idling processes
            UpdateIdleProcesses();

            // Update label controls
            lblCurrentRemaining.Text = localization.strings.update_games_status;
            lblCurrentStatus.Text = localization.strings.currently_ingame;

            lblGameName.Visible = false;
            lblHoursPlayed.Visible = false;
            ssFooter.Visible = true;
            gameToolStripMenuItem.Enabled = true;
            blacklistCurrentGameToolStripMenuItem.Enabled = false;

            // Start the animated "working" gif
            picIdleStatus.Visible = true; //Image = Settings.Default.customTheme ? Resources.imgSpinInv : Resources.imgSpin;

            // Start the timer that will check if drops remain
            EnableCardDropCheckTimer();

            // Reset the timer
            TimeLeft = 360;

            // Show game
            GamesState.Visible = true;
            picApp.Visible = false;
            RefreshGamesStateListView();

            ShowInterruptiveButtons();
            LayoutMainControls();

            SetFormHeight(3.86);
        }

        /// <summary>
        /// FAST MODE: Idle simultaneous for a short period
        /// </summary>
        private void StartMultipleIdleFastMode()
        {
            CurrentBadge = null;
            StartMultipleIdle();
            TimeLeft = 5 * 60;
        }

        /// <summary>
        /// FAST MODE: Stop (simultaneous idling), wait, idle games individually, change back to simultaneous idling
        /// </summary>
        private async Task StartSoloIdleFastMode()
        {
            bool paused = false;
            
            StopIdle();

            lblDrops.Text = localization.strings.loading_next;
            lblDrops.Visible = picReadingPage.Visible = true;
            lblIdle.Visible = false;

            await Task.Delay(5 * 1000);
            picReadingPage.Visible = false;
            lblIdle.Visible = lblDrops.Visible = true;


            foreach (var badge in (CanIdleBadges.Where(b => (!Equals(b, CurrentBadge)
                                                            && CanIdleBadges.ToList().IndexOf(b) < MaxSimultanousCards))))
            {
                StartSoloIdle(badge);               // Idle current game
                TimeLeft = 5;                       // Set the timer to 5 sec
                UpdateStateInfo();                  // Update information labels
                await Task.Delay(TimeLeft * 1000);  // Wait 5 sec

                if (!tmrCardDropCheck.Enabled)
                {
                    paused = true;                  // The pause button has been triggered
                    break;                          // Breaks the loop to "pause" (cancel) idling
                }

                StopIdle();                         // Stop idling before moving on to the next game
            }
            
            if (!paused)
            {
                StartMultipleIdleFastMode();        // Start the simultaneous idling
            }
        }

        public void IdleComplete()
        {
            // Deactivate the timer control and inform the user that the program is finished
            bool wasTargetHours = Settings.Default.IdlingModeTargetHours;
            lblCurrentStatus.Text = wasTargetHours
                ? localization.strings.target_hours_complete
                : localization.strings.idling_complete;
            lblCurrentStatus.Enabled = true;

            lblGameName.Visible = false;
            btnPause.Visible = false;
            lnkStopHourBoost.Visible = false;

            if (wasTargetHours)
            {
                Settings.Default.IdlingModeTargetHours = false;
                Settings.Default.IdlingModeWhitelist = false;
                Settings.Default.fastMode = true;
                Settings.Default.Save();

                lblDrops.Visible = false;
                lblIdle.Visible = false;
                btnSkip.Visible = false;
            }
            else
            {
                btnSkip.Visible = true;
            }

            // Resize the form
            int neededWidth = lblCurrentStatus.Right + btnSkip.Width + 28;
            if (WindowState == FormWindowState.Normal && neededWidth > ClientSize.Width)
            {
                ClientSize = new Size(neededWidth, ClientSize.Height);
            }
            SetFormHeight(2.000);

            if (Settings.Default.ShutdownWindowsOnDone)
            {
                Settings.Default.ShutdownWindowsOnDone = false;
                Settings.Default.Save();

                StartShutdownProcess();

                if (MessageBox.Show(localization.strings.shutdown_abort_msg,
                                    localization.strings.shutdown_abort_title, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) == DialogResult.Cancel)
                {
                    AbortShutdownProcess();
                }
                else
                {
                    Form1_Closing(this, null);
                }
            }
        }

        internal void UpdateStateInfo()
        {
            if (ReloadCount == 0)
            {
                int numberOfCardsInIdle = CanIdleBadges.Count(b => b.InIdle);

                lblIdle.Text = string.Format(
                    "{0} " + localization.strings.games_left_to_idle
                    + ", {1} " + localization.strings.idle_now
                    + ".", ((CardsRemaining > 0 || Settings.Default.IdlingModeTargetHours) ? GamesRemaining : numberOfCardsInIdle), numberOfCardsInIdle);
                if (Settings.Default.IdlingModeTargetHours)
                {
                    lblDrops.Text = string.Format(localization.strings.target_hours_status, Settings.Default.TargetHours.ToString("0.0"));
                    lblDrops.Visible = GamesRemaining != 0;
                }
                else
                {
                    lblDrops.Text = CardsRemaining + " " + localization.strings.card_drops_remaining;
                    lblDrops.Visible = CardsRemaining > 0;
                }
                lblIdle.Visible = GamesRemaining != 0;
                UpdateStopHourBoostLink();
            }
        }

        public void UpdateIdleProcesses()
        {
            foreach (var badge in CanIdleBadges)
            {
                if (Settings.Default.IdlingModeTargetHours)
                {
                    if (badge.HoursPlayed >= Settings.Default.TargetHours && badge.InIdle)
                        badge.StopIdle();

                    if (badge.HoursPlayed < Settings.Default.TargetHours && CanIdleBadges.Count(b => b.InIdle) < MaxSimultanousCards)
                        badge.Idle();
                }
                else if (Settings.Default.fastMode || Settings.Default.IdlingModeWhitelist)
                {
                    if (CanIdleBadges.Count(b => b.InIdle) < MaxSimultanousCards)
                        badge.Idle();
                }
                else
                {
                    if (badge.HoursPlayed >= 2 && badge.InIdle)
                        badge.StopIdle();

                    if (badge.HoursPlayed < 2 && CanIdleBadges.Count(b => b.InIdle) < MaxSimultanousCards)
                        badge.Idle();
                }
            }

            RefreshGamesStateListView();

            if (!CanIdleBadges.Any(b => b.InIdle))
                NextIdle();

            UpdateStateInfo();
        }

        private void BackfillExitedTargetHoursGames()
        {
            if (!Settings.Default.IdlingModeTargetHours || !IsSteamReady || AllBadges == null)
                return;

            bool needsUpdate = false;
            foreach (var badge in AllBadges.ToList())
            {
                if (badge.WasStarted && !badge.InIdle)
                {
                    needsUpdate = true;
                    badge.FailedLaunchCount++;
                    badge.StopIdle();
                    if (badge.FailedLaunchCount >= 2)
                    {
                        AllBadges.Remove(badge);
                    }
                }
            }

            if (!needsUpdate && CanIdleBadges.Count(b => b.InIdle) < MaxSimultanousCards && CanIdleBadges.Any(b => !b.InIdle))
            {
                needsUpdate = true;
            }

            if (needsUpdate)
            {
                if (CanIdleBadges.Any())
                {
                    UpdateIdleProcesses();
                    if (CanIdleBadges.Count() == 1 && CurrentBadge == null)
                    {
                        StartSoloIdle(CanIdleBadges.First());
                    }
                }
                else
                {
                    StopIdle();
                    IdleComplete();
                }
            }
        }

        private void GamesState_ColumnClick(object sender, ColumnClickEventArgs e)
        {
            if (e.Column == _gamesSortColumn)
            {
                _gamesSortAscending = !_gamesSortAscending;
            }
            else
            {
                _gamesSortColumn = e.Column;
                _gamesSortAscending = (e.Column == 0);
            }
            RefreshGamesStateListView();
            UpdateStateInfo();
        }

        private void RefreshGamesStateListView()
        {
            GamesState.BeginUpdate();
            try
            {
                GamesState.Items.Clear();

                var idlingBadges = CanIdleBadges.Where(b => b.InIdle);
                IEnumerable<Badge> sorted = _gamesSortColumn == 1
                    ? (_gamesSortAscending
                        ? idlingBadges.OrderBy(b => b.HoursPlayed).ThenBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase)
                        : idlingBadges.OrderByDescending(b => b.HoursPlayed).ThenBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase))
                    : (_gamesSortAscending
                        ? idlingBadges.OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase)
                        : idlingBadges.OrderByDescending(b => b.Name, StringComparer.CurrentCultureIgnoreCase));

                foreach (var badge in sorted)
                {
                    var line = new ListViewItem(badge.Name);
                    line.SubItems.Add(badge.HoursPlayed.ToString("0.0"));
                    GamesState.Items.Add(line);
                }

                string arrow = _gamesSortAscending ? " ▲" : " ▼";
                GamesState.Columns[0].Text = localization.strings.name + (_gamesSortColumn == 0 ? arrow : string.Empty);
                GamesState.Columns[1].Text = localization.strings.hours + (_gamesSortColumn == 1 ? arrow : string.Empty);

                int hoursIdx = GamesState.Columns.IndexOf(Hours);
                bool hideHours = Settings.Default.IdlingModeWhitelist && !Settings.Default.IdlingModeTargetHours;
                if (hideHours)
                {
                    GamesState.Columns[hoursIdx].Width = 0;
                }
                else if (GamesState.Columns[hoursIdx].Width == 0)
                {
                    GamesState.Columns[hoursIdx].Width = 65;
                }

                // JN: Recolor the listview
                GamesState.BackColor = Settings.Default.customTheme ? Color.FromArgb(32, 32, 32) : Settings.Default.colorBgdOriginal;
                GamesState.ForeColor = Settings.Default.customTheme ? Settings.Default.colorTxt : Settings.Default.colorTxtOriginal;
            }
            finally
            {
                GamesState.EndUpdate();
            }

            if (GamesState.Items.Count > 0)
            {
                GamesState.EnsureVisible(0);
            }
            ThemeManager.AutoFillFirstColumn(GamesState);
        }
        #endregion

        #region MISC
        private static void PreventSleep()
        {
            NativeMethods.SetThreadExecutionState(NativeMethods.ExecutionState.EsContinuous | NativeMethods.ExecutionState.EsSystemRequired);
        }

        private static void AllowSleep()
        {
            NativeMethods.SetThreadExecutionState(NativeMethods.ExecutionState.EsContinuous);
        }

        private static void CreateShutdownProcess(String parameters)
        {
            var psi = new ProcessStartInfo("shutdown", parameters);
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            Process.Start(psi);
        }

        private static void AbortShutdownProcess()
        {
            CreateShutdownProcess("/a");
        }

        private static void StartShutdownProcess()
        {
            CreateShutdownProcess("/s /c \"Idle Master Reborn is about to shutdown Windows.\" /t 300");
        }

        private void CopyResource(string resourceName, string file)
        {
            using (var resource = GetType().Assembly.GetManifestResourceStream(resourceName))
            {
                if (resource == null)
                {
                    return;
                }
                using (Stream output = File.OpenWrite(file))
                {
                    resource.CopyTo(output);
                }
            }
        }

        /// <summary>
        /// Performs reset to initial state
        /// </summary>
        private void ResetClientStatus()
        {
            // Clear the settings
            Settings.Default.sessionid = string.Empty;
            Settings.Default.steamLogin = string.Empty;
            Settings.Default.steamLoginSecure = string.Empty;
            Settings.Default.steamMachineAuth = string.Empty;
            Settings.Default.steamRememberLogin = string.Empty;
            Settings.Default.myProfileURL = string.Empty;
            Settings.Default.steamparental = string.Empty;
            Settings.Default.Save();

            // Stop the steam-idle process
            StopIdle();

            // Clear the badges list
            AllBadges.Clear();

            // Resize the form
            SetFormHeight(1.625);

            // Set timer intervals
            tmrCheckSteam.Interval = 500;
            tmrCheckCookieData.Interval = 500;

            // Hide signed user name
            if (Settings.Default.showUsername)
            {
                lblSignedOnAs.Text = String.Empty;
                lblSignedOnAs.Visible = false;
            }

            // Hide spinners
            picReadingPage.Visible = false;

            // Hide lblDrops and lblIdle
            lblDrops.Visible = false;
            lblIdle.Visible = false;

            // Set IsCookieReady to false
            IsCookieReady = false;

            // Re-enable tmrReadyToGo
            tmrReadyToGo.Enabled = true;
            RefreshAccountsMenu();
        }
        #endregion

        #region FORM
        private void ResetFormDesign()
        {
            picReadingPage.Visible = false;
            picIdleStatus.Visible = false;
            lblDrops.Text = localization.strings.badge_didnt_load.Replace("__num__", "10");
            lblIdle.Text = "";

            // Set the form height
            SetFormHeight(1.625);
            ssFooter.Visible = false;
        }

        private void frmMain_Load(object sender, EventArgs e)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string steamApiPath = Path.Combine(baseDir, "steam_api.dll");
            string steamIdlePath = Path.Combine(baseDir, "steam-idle.exe");
            if (!File.Exists(steamApiPath))
            {
                CopyResource("IdleMasterReborn.Resources.steam_api.dll", steamApiPath);
            }
            if (!File.Exists(steamIdlePath))
            {
                CopyResource("IdleMasterReborn.Resources.steam-idle.exe", steamIdlePath);
            }

            // Update the settings, if needed.  When the application updates, settings will persist.
            if (Settings.Default.updateNeeded)
            {
                Settings.Default.Upgrade();
                Settings.Default.updateNeeded = false;
                Settings.Default.Save();
            }

            // Set the interface language from the settings
            if (Settings.Default.language != "")
            {
                string language_string = "";
                switch (Settings.Default.language)
                {
                    case "Chinese (Simplified, China)":
                        language_string = "zh-CN";
                        break;
                    case "Chinese (Traditional, China)":
                        language_string = "zh-TW";
                        break;
                    case "Czech":
                        language_string = "cs";
                        break;
                    case "Dutch":
                        language_string = "nl";
                        break;
                    case "English":
                        language_string = "en";
                        break;
                    case "Finnish":
                        language_string = "fi";
                        break;
                    case "French":
                        language_string = "fr";
                        break;
                    case "German":
                        language_string = "de";
                        break;
                    case "Greek":
                        language_string = "el";
                        break;
                    case "Hungarian":
                        language_string = "hu";
                        break;
                    case "Italian":
                        language_string = "it";
                        break;
                    case "Japanese":
                        language_string = "ja";
                        break;
                    case "Korean":
                        language_string = "ko";
                        break;
                    case "Norwegian":
                        language_string = "no";
                        break;
                    case "Polish":
                        language_string = "pl";
                        break;
                    case "Portuguese":
                        language_string = "pt-PT";
                        break;
                    case "Portuguese (Brazil)":
                        language_string = "pt-BR";
                        break;
                    case "Romanian":
                        language_string = "ro";
                        break;
                    case "Russian":
                        language_string = "ru";
                        break;
                    case "Spanish":
                        language_string = "es";
                        break;
                    case "Swedish":
                        language_string = "sv";
                        break;
                    case "Thai":
                        language_string = "th";
                        break;
                    case "Turkish":
                        language_string = "tr";
                        break;
                    case "Ukrainian":
                        language_string = "uk";
                        break;
                    case "Croatian":
                        language_string = "hr";
                        break;
                    default:
                        language_string = "en";
                        break;
                }
                Thread.CurrentThread.CurrentUICulture = new CultureInfo(language_string);
            }

            // Localize form elements
            fileToolStripMenuItem.Text = localization.strings.file;
            gameToolStripMenuItem.Text = localization.strings.game;
            helpToolStripMenuItem.Text = localization.strings.help;
            settingsToolStripMenuItem.Text = localization.strings.settings;
            blacklistToolStripMenuItem.Text = localization.strings.blacklist;
            accountsToolStripMenuItem.Text = localization.strings.accounts;
            exitToolStripMenuItem.Text = localization.strings.exit;
            pauseIdlingToolStripMenuItem.Text = localization.strings.pause_idling;
            resumeIdlingToolStripMenuItem.Text = localization.strings.resume_idling;
            skipGameToolStripMenuItem.Text = localization.strings.skip_current_game;
            reloadBadgesToolStripMenuItem.Text = localization.strings.reload_badges;
            hourBoostToolStripMenuItem.Text = localization.strings.hour_boost_menu;
            UpdateStopHourBoostLink();
            blacklistCurrentGameToolStripMenuItem.Text = localization.strings.blacklist_current_game;
            statisticsToolStripMenuItem.Text = localization.strings.statistics;
            checkForUpdatesToolStripMenuItem.Text = localization.strings.check_for_updates;
            aboutToolStripMenuItem.Text = localization.strings.about;
            lnkSignIn.Text = "(" + localization.strings.sign_in + ")";
            lnkResetCookies.Text = "(" + localization.strings.sign_out + ")";
            toolStripStatusLabel1.Text = localization.strings.next_check;
            toolStripStatusLabel1.ToolTipText = localization.strings.next_check;

            lblSignedOnAs.Text = localization.strings.signed_in_as;
            GamesState.Columns[0].Text = localization.strings.name;
            GamesState.Columns[1].Text = localization.strings.hours;

            // Set the form height and scale element positions for current DPI
            SetFormHeight(1.625);
            using (var graphics = CreateGraphics())
            {
                var point = new Point(Convert.ToInt32(graphics.DpiX * 2.15), Convert.ToInt32(lnkLatestRelease.Location.Y));
                lnkLatestRelease.Location = point;
            }
            LayoutMainControls();
            UpdateStopHourBoostLink();

            ThemeManager.ApplyThemeSetting();
            SetTheme();
            mnuTop.Renderer = ThemeManager.CreateMenuRenderer(Settings.Default.customTheme);
            ThemeManager.ApplyVisualPolish(this, Settings.Default.customTheme);
            SetupTrayMenu();
            RefreshAccountsMenu();
            SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;

            //Prevent Sleep
            if (Settings.Default.NoSleep)
            {
                PreventSleep();
            }

            CheckForUpdatesAsync(false);
        }

        private void SystemEvents_UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (string.IsNullOrEmpty(Settings.Default.themeMode) || string.Equals(Settings.Default.themeMode, "auto", StringComparison.OrdinalIgnoreCase))
            {
                ThemeManager.ApplyThemeSetting();
                if (IsDisposed)
                    return;

                if (InvokeRequired)
                    BeginInvoke(new Action(SetTheme));
                else
                    SetTheme();
            }
        }

        private void frmMain_FormClose(object sender, FormClosedEventArgs e)
        {
            SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged;
            if (Settings.Default.NoSleep)
            {
                AllowSleep();
            }
            StopIdle();
        }

        private void SetFormHeight(double dpiFactor)
        {
            using (var graphics = CreateGraphics())
            {
                _lastNormalHeight = Convert.ToInt32(graphics.DpiY * dpiFactor);
            }
            if (WindowState == FormWindowState.Normal)
            {
                Height = _lastNormalHeight;
            }
        }

        private void frmMain_Resize(object sender, EventArgs e)
        {
            if (WindowState == FormWindowState.Minimized)
            {
                if (Settings.Default.minToTray)
                {
                    notifyIcon1.Visible = true;
                    Hide();
                }
            }
            else if (WindowState == FormWindowState.Normal)
            {
                notifyIcon1.Visible = false;
                if (_lastNormalHeight > 0 && Height != _lastNormalHeight)
                {
                    Height = _lastNormalHeight;
                }
            }
        }

        private void Form1_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            //Restore Sleep Settings on close
            if (Settings.Default.NoSleep == true)
            {
                AllowSleep();
            }
            this.Close();
        }
        #endregion

        #region BUTTONS
        private void ShowInterruptiveButtons()
        {
            // Set the correct buttons on the form for pause / resume
            btnResume.Visible = false;
            resumeIdlingToolStripMenuItem.Enabled = false;

            btnPause.Visible = true;
            pauseIdlingToolStripMenuItem.Enabled = true;

            if (Settings.Default.fastMode || Settings.Default.IdlingModeWhitelist || Settings.Default.IdlingModeTargetHours)
            {
                btnSkip.Visible = false;
                skipGameToolStripMenuItem.Enabled = false;
            }
            else
            {
                btnSkip.Visible = true;
                skipGameToolStripMenuItem.Enabled = true;
            }
        }

        private async void btnSkip_Click(object sender, EventArgs e)
        {
            if (!IsSteamReady)
                return;

            StopIdle();
            AllBadges.RemoveAll(b => Equals(b, CurrentBadge));

            if (!CanIdleBadges.Any())
            {
                // If there are no more games to idle, reload the badges
                picReadingPage.Visible = true;
                lblIdle.Visible = false;
                lblDrops.Visible = true;
                lblDrops.Text = GetLoadingStatusText();
                await LoadBadgesAsync();
            }

            StartIdle();
        }

        private void btnPause_Click(object sender, EventArgs e)
        {
            if (!IsSteamReady)
                return;

            // Stop the steam-idle process
            StopIdle();

            // Indicate to the user that idling has been paused
            lblCurrentStatus.Text = localization.strings.idling_paused;

            // Set the correct button visibility
            btnResume.Visible = true;
            btnPause.Visible = false;
            pauseIdlingToolStripMenuItem.Enabled = false;
            resumeIdlingToolStripMenuItem.Enabled = true;

            // Focus the resume button
            btnResume.Focus();
        }

        private void btnResume_Click(object sender, EventArgs e)
        {
            // Resume idling
            StartIdle();

            pauseIdlingToolStripMenuItem.Enabled = true;
            resumeIdlingToolStripMenuItem.Enabled = false;
        }

        private void SetupTrayMenu()
        {
            if (trayMenu == null)
            {
                trayMenu = new ContextMenuStrip();
                var showItem = new ToolStripMenuItem(localization.strings.tray_show);
                showItem.Click += (s, args) =>
                {
                    Show();
                    WindowState = FormWindowState.Normal;
                    Activate();
                };

                var pauseResumeItem = new ToolStripMenuItem(localization.strings.pause_idling.Replace("&", ""));
                pauseResumeItem.Click += (s, args) =>
                {
                    if (btnPause.Visible)
                        btnPause.PerformClick();
                    else if (btnResume.Visible)
                        btnResume.PerformClick();
                };

                var exitItem = new ToolStripMenuItem(localization.strings.exit.Replace("&", ""));
                exitItem.Click += (s, args) => Close();

                trayMenu.Items.Add(showItem);
                trayMenu.Items.Add(pauseResumeItem);
                trayMenu.Items.Add(new ToolStripSeparator());
                trayMenu.Items.Add(exitItem);

                trayMenu.Opening += (s, args) =>
                {
                    pauseResumeItem.Visible = btnPause.Visible || btnResume.Visible;
                    pauseResumeItem.Text = (btnResume.Visible ? localization.strings.resume_idling : localization.strings.pause_idling).Replace("&", "");
                };

                notifyIcon1.ContextMenuStrip = trayMenu;
            }

            bool customTheme = Settings.Default.customTheme;
            Color bg = customTheme ? Settings.Default.colorBgd : Settings.Default.colorBgdOriginal;
            Color txt = customTheme ? Settings.Default.colorTxt : Settings.Default.colorTxtOriginal;
            trayMenu.Renderer = ThemeManager.CreateMenuRenderer(customTheme);
            trayMenu.BackColor = bg;
            trayMenu.ForeColor = txt;
            foreach (ToolStripItem item in trayMenu.Items)
            {
                item.BackColor = bg;
                item.ForeColor = txt;
            }
        }

        private void notifyIcon1_MouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                Show();
                WindowState = FormWindowState.Normal;
                Activate();
            }
        }

        private void notifyIcon1_MouseDoubleClick(object sender, MouseEventArgs e)
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        public void RestoreAndActivate()
        {
            if (IsDisposed)
                return;

            notifyIcon1.Visible = false;
            if (!Visible)
            {
                Show();
            }
            if (WindowState == FormWindowState.Minimized)
            {
                WindowState = FormWindowState.Normal;
            }

            bool prevTopMost = TopMost;
            TopMost = true;
            TopMost = prevTopMost;
            BringToFront();
            Activate();
        }
        #endregion

        #region MENU ITEMS
        private void exitToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void blacklistToolStripMenuItem_Click(object sender, EventArgs e)
        {
            using (var frm = new frmBlacklist())
            {
                frm.ShowDialog();
            }

            if (CurrentBadge != null && Settings.Default.blacklist.Cast<string>().Any(appid => appid == CurrentBadge.StringId))
                btnSkip.PerformClick();
        }

        private void blacklistCurrentGameToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (CurrentBadge == null)
                return;

            Settings.Default.blacklist.Add(CurrentBadge.StringId);
            Settings.Default.Save();

            btnSkip.PerformClick();
        }
        private void statisticsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            using (var frm = new frmStatistics(statistics))
            {
                frm.ShowDialog();
            }
        }

        private void settingsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            // Show the form
            String previous = Settings.Default.sort;
            Boolean previous_behavior = Settings.Default.OnlyOneGameIdle;
            Boolean previous_behavior2 = Settings.Default.OneThenMany;
            Boolean previous_behavior3 = Settings.Default.fastMode;
            Boolean previous_behavior4 = Settings.Default.IdlingModeWhitelist;
            Boolean previous_behavior5 = Settings.Default.IdlingModeTargetHours;
            using (Form frm = new frmSettings())
            {
                frm.ShowDialog();
            }

            if (previous != Settings.Default.sort || previous_behavior != Settings.Default.OnlyOneGameIdle || previous_behavior2 != Settings.Default.OneThenMany
                || previous_behavior3 != Settings.Default.fastMode || previous_behavior4 != Settings.Default.IdlingModeWhitelist || previous_behavior5 != Settings.Default.IdlingModeTargetHours)
            {
                StopIdle();
                AllBadges.Clear();
                tmrReadyToGo.Enabled = true;
            }

            if (Settings.Default.showUsername && IsCookieReady)
            {
                lblSignedOnAs.Text = SteamProfile.GetSignedAs();
                lblSignedOnAs.Visible = Settings.Default.showUsername;
            }
        }

        private void pauseIdlingToolStripMenuItem_Click(object sender, EventArgs e)
        {
            btnPause.PerformClick();
        }

        private void resumeIdlingToolStripMenuItem_Click(object sender, EventArgs e)
        {
            btnResume.PerformClick();
        }

        private void skipGameToolStripMenuItem_Click(object sender, EventArgs e)
        {
            btnSkip.PerformClick();
        }

        private async void reloadBadgesToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (!IsCookieReady || !IsSteamReady)
                return;

            StopIdle();
            AllBadges.Clear();
            picReadingPage.Visible = true;
            lblIdle.Visible = false;
            lblDrops.Visible = true;
            lblDrops.Text = GetLoadingStatusText();
            await LoadBadgesAsync();
            StartIdle();
        }

        private void hourBoostToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (!IsCookieReady)
                return;

            using (var frm = new frmGameLibrary(this))
            {
                frm.ShowDialog();
                UpdateStopHourBoostLink();
            }
        }

        private void lnkStopHourBoost_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            BeginNewIdleSession();
            Settings.Default.IdlingModeTargetHours = false;
            Settings.Default.IdlingModeWhitelist = false;
            Settings.Default.fastMode = true;
            Settings.Default.Save();

            UpdateStopHourBoostLink();
            AllBadges.Clear();
            ReloadCount = 0;
            tmrReadyToGo.Enabled = true;
        }

        private void aboutToolStripMenuItem_Click(object sender, EventArgs e)
        {
            using (var frm = new frmAbout())
            {
                frm.ShowDialog();
            }
        }

        private void checkForUpdatesToolStripMenuItem_Click(object sender, EventArgs e)
        {
            CheckForUpdatesAsync(true);
        }

        private void lnkLatestRelease_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            try
            {
                Process.Start(_latestReleaseUrl);
            }
            catch (Exception ex)
            {
                Logger.Exception(ex, "frmMain -> lnkLatestRelease_LinkClicked");
            }
        }

        private async void CheckForUpdatesAsync(bool interactive)
        {
            if (interactive)
                checkForUpdatesToolStripMenuItem.Enabled = false;

            try
            {
                var result = await UpdateChecker.CheckForUpdatesAsync();
                if (IsDisposed)
                    return;

                string currentStr = "v" + result.CurrentVersion.ToString(3);

                if (!result.Success)
                {
                    if (interactive)
                    {
                        MessageBox.Show(
                            localization.strings.update_check_failed.Replace("__error__", result.ErrorMessage ?? ""),
                            localization.strings.check_for_updates.Replace("&", ""),
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                    }
                    return;
                }

                if (result.UpdateAvailable)
                {
                    _latestReleaseUrl = string.IsNullOrEmpty(result.ReleaseUrl)
                        ? UpdateChecker.ReleasesUrl
                        : result.ReleaseUrl;
                    string latestStr = string.IsNullOrEmpty(result.LatestTag)
                        ? "v" + result.LatestVersion.ToString(3)
                        : result.LatestTag;

                    lnkLatestRelease.Text = localization.strings.update_available_title + " (" + latestStr + ")";
                    lnkLatestRelease.Visible = true;

                    if (interactive)
                    {
                        string msg = localization.strings.update_available_message
                            .Replace("__latest__", latestStr)
                            .Replace("__current__", currentStr);
                        var dr = MessageBox.Show(
                            msg,
                            localization.strings.update_available_title,
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Information);
                        if (dr == DialogResult.Yes)
                        {
                            Process.Start(_latestReleaseUrl);
                        }
                    }
                }
                else if (interactive)
                {
                    MessageBox.Show(
                        localization.strings.up_to_date_message.Replace("__current__", currentStr),
                        localization.strings.check_for_updates.Replace("&", ""),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                Logger.Exception(ex, "frmMain -> CheckForUpdatesAsync");
                if (interactive && !IsDisposed)
                {
                    MessageBox.Show(
                        localization.strings.update_check_failed.Replace("__error__", ex.Message),
                        localization.strings.check_for_updates.Replace("&", ""),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            }
            finally
            {
                if (interactive && !IsDisposed)
                    checkForUpdatesToolStripMenuItem.Enabled = true;
            }
        }

        private void RefreshAccountsMenu()
        {
            accountsToolStripMenuItem.DropDownItems.Clear();

            bool customTheme = Settings.Default.customTheme;
            Color bgColor = customTheme ? Settings.Default.colorBgd : Settings.Default.colorBgdOriginal;
            Color txtColor = customTheme ? Settings.Default.colorTxt : Settings.Default.colorTxtOriginal;

            accountsToolStripMenuItem.DropDown.Renderer = mnuTop.Renderer;
            accountsToolStripMenuItem.DropDown.BackColor = bgColor;
            accountsToolStripMenuItem.DropDown.ForeColor = txtColor;

            var accounts = AccountManager.LoadAccounts();
            string currentSteamId = SteamProfile.GetSteamId();

            foreach (var acc in accounts)
            {
                var account = acc;
                string label = string.IsNullOrWhiteSpace(account.DisplayName)
                    ? account.SteamId
                    : string.Format("{0} ({1})", account.DisplayName, account.SteamId);

                var item = new ToolStripMenuItem(label);
                item.Checked = !string.IsNullOrWhiteSpace(currentSteamId) && account.SteamId == currentSteamId;
                item.BackColor = bgColor;
                item.ForeColor = txtColor;
                item.Click += (s, args) =>
                {
                    StopIdle();
                    AllBadges.Clear();
                    AccountManager.ApplyAccount(account);
                    if (Settings.Default.showUsername)
                    {
                        lblSignedOnAs.Text = SteamProfile.GetSignedAs();
                        lblSignedOnAs.Visible = true;
                    }
                    IsCookieReady = true;
                    ReloadCount = 0;
                    tmrReadyToGo.Enabled = true;
                    RefreshAccountsMenu();
                };
                accountsToolStripMenuItem.DropDownItems.Add(item);
            }

            if (accounts.Count > 0)
            {
                accountsToolStripMenuItem.DropDownItems.Add(new ToolStripSeparator());
            }

            var addItem = new ToolStripMenuItem(localization.strings.add_account);
            addItem.BackColor = bgColor;
            addItem.ForeColor = txtColor;
            addItem.Click += (s, args) =>
            {
                using (var frm = new frmBrowser())
                {
                    if (frm.ShowDialog() == DialogResult.OK)
                    {
                        StopIdle();
                        AllBadges.Clear();
                        if (Settings.Default.showUsername)
                        {
                            lblSignedOnAs.Text = SteamProfile.GetSignedAs();
                            lblSignedOnAs.Visible = true;
                        }
                        IsCookieReady = true;
                        ReloadCount = 0;
                        tmrReadyToGo.Enabled = true;
                        RefreshAccountsMenu();
                    }
                }
            };
            accountsToolStripMenuItem.DropDownItems.Add(addItem);

            if (accounts.Count > 0)
            {
                var removeMenu = new ToolStripMenuItem(localization.strings.remove_account);
                removeMenu.BackColor = bgColor;
                removeMenu.ForeColor = txtColor;
                removeMenu.DropDown.Renderer = mnuTop.Renderer;
                removeMenu.DropDown.BackColor = bgColor;
                removeMenu.DropDown.ForeColor = txtColor;
                var removeDropDown = removeMenu.DropDown as ToolStripDropDownMenu;
                if (removeDropDown != null)
                {
                    removeDropDown.ShowImageMargin = false;
                }

                foreach (var acc in accounts)
                {
                    var account = acc;
                    string label = string.IsNullOrWhiteSpace(account.DisplayName)
                        ? account.SteamId
                        : string.Format("{0} ({1})", account.DisplayName, account.SteamId);

                    var remItem = new ToolStripMenuItem(label);
                    remItem.BackColor = bgColor;
                    remItem.ForeColor = txtColor;
                    remItem.Click += (s, args) =>
                    {
                        AccountManager.RemoveAccount(account.SteamId);
                        if (!string.IsNullOrWhiteSpace(currentSteamId) && account.SteamId == currentSteamId)
                        {
                            ResetClientStatus();
                        }
                        else
                        {
                            RefreshAccountsMenu();
                        }
                    };
                    removeMenu.DropDownItems.Add(remItem);
                }

                accountsToolStripMenuItem.DropDownItems.Add(removeMenu);
            }
        }
        #endregion

        #region LINKS
        private void lblGameName_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            if (CurrentBadge == null)
                return;

            Process.Start("https://store.steampowered.com/app/" + CurrentBadge.AppId);
        }

        private void lblCurrentRemaining_Click(object sender, EventArgs e)
        {
            if (TimeLeft > 2)
            {
                TimeLeft = 2;
            }
        }

        private void lnkResetCookies_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            ResetClientStatus();
        }

        private void lnkSignIn_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            using (var frm = new frmBrowser())
            {
                if (frm.ShowDialog() == DialogResult.OK)
                {
                    RefreshAccountsMenu();
                }
            }
        }
        #endregion

        #region TIMERS
        private void tmrBadgeReload_Tick(object sender, EventArgs e)
        {
            ReloadCount = ReloadCount + 1;
            lblDrops.Text = localization.strings.badge_didnt_load.Replace("__num__", (10 - ReloadCount).ToString());

            if (ReloadCount == 10)
            {
                tmrBadgeReload.Enabled = false;
                tmrReadyToGo.Enabled = true;
                ReloadCount = 0;
            }
        }

        private void tmrStatistics_Tick(object sender, EventArgs e)
        {
            statistics.increaseMinutesIdled();
            statistics.checkCardRemaining((uint)CardsRemaining);
        }

        private void tmrStartNext_Tick(object sender, EventArgs e)
        {
            tmrStartNext.Enabled = false;
            StartIdle();
        }

        private async void tmrReadyToGo_Tick(object sender, EventArgs e)
        {
            if (!IsCookieReady || !IsSteamReady)
                return;

            if (Settings.Default.showUsername)
            {
                lblSignedOnAs.Text = SteamProfile.GetSignedAs();
                lblSignedOnAs.Visible = true;
            }

            lblDrops.Visible = true;
            lblDrops.Text = GetLoadingStatusText();
            lblIdle.Visible = false;
            picReadingPage.Visible = true;

            tmrReadyToGo.Enabled = false;
            int session = _idleSessionVersion;

            if (await CookieClient.IsLogined())
            {
                if (session != _idleSessionVersion)
                    return;

                tmrReadyToGo.Interval = 1000;
                AccountManager.SaveCurrentAccount();
                RefreshAccountsMenu();
                await LoadBadgesAsync();
                if (session != _idleSessionVersion)
                    return;

                StartIdle();
            }
            else
            {
                if (string.IsNullOrEmpty(Settings.Default.myProfileURL))
                {
                    tmrReadyToGo.Interval = 1000;
                    ResetClientStatus();
                }
                else
                {
                    tmrReadyToGo.Interval = 15000;
                    tmrReadyToGo.Enabled = true;
                }
            }
        }

        private async void tmrCardDropCheck_Tick(object sender, EventArgs e)
        {
            if (Settings.Default.IdlingModeWhitelist && !Settings.Default.IdlingModeTargetHours)
            {
                DisableCardDropCheckTimer();
            }
            else if (Settings.Default.IdlingModeTargetHours && TimeLeft <= 0)
            {
                DisableCardDropCheckTimer();
                var games = await SteamLibrary.GetOwnedGamesAsync();
                if (games.Count == 0 && await CookieClient.RefreshLoginToken())
                {
                    games = await SteamLibrary.GetOwnedGamesAsync();
                }

                var gameMap = new Dictionary<int, OwnedGame>();
                foreach (var g in games)
                {
                    if (!gameMap.ContainsKey(g.AppId))
                    {
                        gameMap[g.AppId] = g;
                    }
                }

                foreach (var badge in AllBadges.ToList())
                {
                    OwnedGame updated;
                    if (gameMap.TryGetValue(badge.AppId, out updated))
                    {
                        badge.HoursPlayed = updated.HoursPlayed;
                    }

                    if (badge.HoursPlayed >= Settings.Default.TargetHours)
                    {
                        if (badge.InIdle)
                        {
                            badge.StopIdle();
                        }
                        AllBadges.Remove(badge);
                    }
                }

                if (CanIdleBadges.Any())
                {
                    UpdateIdleProcesses();
                    if (CanIdleBadges.Count() == 1 && CurrentBadge == null)
                    {
                        StartSoloIdle(CanIdleBadges.First());
                    }
                    TimeLeft = 120;
                    EnableCardDropCheckTimer();
                }
                else
                {
                    StopIdle();
                    IdleComplete();
                }
            }
            else if (TimeLeft <= 0)
            {
                DisableCardDropCheckTimer();
                if (CurrentBadge != null)
                {
                    CurrentBadge.Idle();
                    await CheckCardDrops(CurrentBadge);
                }

                var isMultipleIdle = CanIdleBadges.Any(b => !Equals(b, CurrentBadge) && b.InIdle);
                if (isMultipleIdle)
                {
                    lblDrops.Visible = true;
                    lblDrops.Text = GetLoadingStatusText();
                    lblIdle.Visible = false;
                    picReadingPage.Visible = true;
                    await LoadBadgesAsync();

                    // If the fast mode is enabled, switch from simultaneous idling to individual idling
                    if (Settings.Default.fastMode)
                    {
                        await StartSoloIdleFastMode();
                        return;
                    }
                    else
                    {
                        UpdateIdleProcesses();

                        isMultipleIdle = CanIdleBadges.Any(b => b.HoursPlayed < 2 && b.InIdle);
                        if (isMultipleIdle)
                            TimeLeft = 360;
                    }
                }

                // Check if user is authenticated and if any badge left to idle
                // There should be check for IsCookieReady, but property is set in timer tick, so it could take some time to be set.
                if (!string.IsNullOrWhiteSpace(Settings.Default.sessionid) && IsSteamReady && CanIdleBadges.Any() && TimeLeft != 0)
                {
                    EnableCardDropCheckTimer();
                }
                else
                {
                    DisableCardDropCheckTimer();
                }
            }
            else
            {
                TimeLeft = TimeLeft - 1;
                lblTimer.Text = TimeSpan.FromSeconds(TimeLeft).ToString(@"mm\:ss");
                if (Settings.Default.IdlingModeTargetHours && IsSteamReady && TimeLeft > 0 && TimeLeft % 5 == 0)
                {
                    BackfillExitedTargetHoursGames();
                }
            }
        }

        private void tmrCheckCookieData_Tick(object sender, EventArgs e)
        {
            // JN: White icons
            var whiteIcons = Settings.Default.whiteIcons;
            var imgFalse = whiteIcons ? Resources.imgFalse_w : Resources.imgFalse;
            var imgTrue = whiteIcons ? Resources.imgTrue_w : Resources.imgTrue;
            SetTheme();

            var connected = !string.IsNullOrWhiteSpace(Settings.Default.sessionid) && !string.IsNullOrWhiteSpace(Settings.Default.steamLoginSecure);

            var colorGreen = Settings.Default.customTheme ? Settings.Default.colorSteamGreen : Color.Green; // Adjust the green depending on the theme

            lblCookieStatus.Text = connected ? localization.strings.idle_master_connected : localization.strings.idle_master_notconnected;
            lblCookieStatus.ForeColor = connected ? colorGreen : this.ForeColor; // JN: Changed the color of "not connected" message
            picCookieStatus.Image = connected ? imgTrue : imgFalse; // JN: Supports dark theme
            lnkSignIn.Visible = !connected;
            lnkResetCookies.Visible = connected;

            int linkX = lblCookieStatus.Right + 6;
            lnkSignIn.Location = new Point(linkX, lnkSignIn.Location.Y);
            lnkResetCookies.Location = new Point(linkX, lnkResetCookies.Location.Y);
            var activeLink = connected ? lnkResetCookies : lnkSignIn;
            int neededWidth = activeLink.Right + 14;
            if (WindowState == FormWindowState.Normal && neededWidth > ClientSize.Width)
            {
                ClientSize = new Size(neededWidth, ClientSize.Height);
            }

            LayoutMainControls();
            IsCookieReady = connected;
        }

        private void tmrCheckSteam_Tick(object sender, EventArgs e)
        {
            // JN: White icons
            var whiteIcons = Settings.Default.whiteIcons;
            var imgFalse = whiteIcons ? Resources.imgFalse_w : Resources.imgFalse;
            var imgTrue = whiteIcons ? Resources.imgTrue_w : Resources.imgTrue;

            var colorGreen = Settings.Default.customTheme ? Settings.Default.colorSteamGreen : Color.Green; // Adjust the green depending on the theme

            var isSteamRunning = SteamAPI.IsSteamRunning() || Settings.Default.ignoreclient;
            bool accountMismatch = false;
            string mismatchKey = "";
            if (!Settings.Default.ignoreclient && isSteamRunning && IsCookieReady)
            {
                string appSteamId = SteamProfile.GetSteamId();
                string clientSteamId = SteamProfile.GetActiveSteamClientId();
                if (!string.IsNullOrEmpty(appSteamId) && !string.IsNullOrEmpty(clientSteamId) &&
                    !string.Equals(appSteamId, clientSteamId, StringComparison.Ordinal))
                {
                    accountMismatch = true;
                    mismatchKey = appSteamId + "|" + clientSteamId;
                }
            }

            if (accountMismatch)
            {
                lblSteamStatus.Text = localization.strings.steam_account_mismatch;
                lblSteamStatus.ForeColor = Settings.Default.customTheme ? Color.FromArgb(255, 193, 7) : Color.DarkOrange;
                picSteamStatus.Image = imgFalse;
                tmrCheckSteam.Interval = 3000;
                skipGameToolStripMenuItem.Enabled = false;
                pauseIdlingToolStripMenuItem.Enabled = false;
                IsSteamReady = false;
                _wasAccountMismatch = true;

                if (AllBadges != null && AllBadges.Any(b => b.InIdle))
                {
                    StopIdle();
                }

                if (!_showingAccountMismatchDialog && _lastAccountMismatchKey != mismatchKey)
                {
                    _lastAccountMismatchKey = mismatchKey;
                    _showingAccountMismatchDialog = true;
                    try
                    {
                        MessageBox.Show(
                            this,
                            localization.strings.steam_account_mismatch_message,
                            localization.strings.steam_account_mismatch_title,
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                    }
                    finally
                    {
                        _showingAccountMismatchDialog = false;
                    }
                }
                return;
            }

            _lastAccountMismatchKey = "";
            lblSteamStatus.Text = isSteamRunning ? (Settings.Default.ignoreclient ? localization.strings.steam_ignored : localization.strings.steam_running) : localization.strings.steam_notrunning;
            lblSteamStatus.ForeColor = isSteamRunning ? colorGreen : this.ForeColor; // JN: Changed color of the not connected status
            picSteamStatus.Image = isSteamRunning ? imgTrue : imgFalse; // JN: Supports dark theme
            tmrCheckSteam.Interval = isSteamRunning ? 5000 : 500;
            skipGameToolStripMenuItem.Enabled = isSteamRunning && btnSkip.Visible;
            pauseIdlingToolStripMenuItem.Enabled = isSteamRunning && btnPause.Visible;
            resumeIdlingToolStripMenuItem.Enabled = isSteamRunning && btnResume.Visible;
            IsSteamReady = isSteamRunning;

            if (_wasAccountMismatch && isSteamRunning && IsCookieReady)
            {
                _wasAccountMismatch = false;
                tmrReadyToGo.Enabled = true;
            }

        }

        public void DisableCardDropCheckTimer()
        {
            tmrCardDropCheck.Stop();
            toolStripStatusLabel1.Visible = lblTimer.Visible = false;
        }

        public void EnableCardDropCheckTimer()
        {
            tmrCardDropCheck.Start();
            toolStripStatusLabel1.Visible = lblTimer.Visible = true;
        }
        #endregion

        #region THEME
        /// <summary>
        /// Changes the color of the main window components to match a Steam-like dark theme
        /// </summary>
        private void SetTheme()
        {
            // Icon images
            ApplyIcons();

            // Read settings
            bool customTheme = Settings.Default.customTheme;

            if (IsCurrentThemeCustom != customTheme)
            {
                IsCurrentThemeCustom = customTheme;

                // Define colors
                FlatStyle buttonStyle = customTheme ? FlatStyle.Flat : FlatStyle.Standard;
                Color colorBgd = customTheme ? Settings.Default.colorBgd : Settings.Default.colorBgdOriginal;
                Color colorTxt = customTheme ? Settings.Default.colorTxt : Settings.Default.colorTxtOriginal;

                // --------------------------
                // -- APPLY THEME SETTINGS --
                // --------------------------

                // Main frame window
                this.BackColor = colorBgd;
                this.ForeColor = colorTxt;

                // Link colors
                lblCurrentStatus.ForeColor = colorTxt;
                lnkLatestRelease.LinkColor
                    = lnkSignIn.LinkColor
                    = lnkResetCookies.LinkColor
                    = lnkStopHourBoost.LinkColor
                    = lblCurrentRemaining.ForeColor
                    = lblGameName.LinkColor
                    = lblCurrentStatus.LinkColor
                    = customTheme ? Color.GhostWhite : Color.Blue;

                // ToolStripMenu Top
                mnuTop.BackColor = colorBgd;
                mnuTop.ForeColor = colorTxt;

                // ToolStripMenuItem and the ToolStripMenuItem dropdowns
                foreach (ToolStripMenuItem item in mnuTop.Items)
                {
                    // Menu item coloring
                    item.BackColor = colorBgd;
                    item.ForeColor = colorTxt;

                    // Dropdown coloring
                    item.DropDown.BackColor = colorBgd;
                    item.DropDown.ForeColor = colorTxt;
                }

                // Game state list (needs to be colored in RefreshGamesStateListView)
                GamesState.BackColor = colorBgd;
                GamesState.ForeColor = colorTxt;

                // lblTimer
                lblTimer.BackColor = colorBgd;
                lblTimer.ForeColor = colorTxt;

                // toolStripStatusLabel1
                toolStripStatusLabel1.BackColor = colorBgd;

                // Footer
                ssFooter.BackColor = colorBgd;

                // Buttons
                btnPause.FlatStyle = btnResume.FlatStyle = btnSkip.FlatStyle = buttonStyle;
                btnPause.BackColor = btnResume.BackColor = btnSkip.BackColor = colorBgd;
                btnPause.ForeColor = btnResume.ForeColor = btnSkip.ForeColor = colorTxt;

                mnuTop.Renderer = ThemeManager.CreateMenuRenderer(customTheme);
                ThemeManager.ApplyVisualPolish(this, customTheme);
                SetupTrayMenu();
                RefreshAccountsMenu();
            }
        }

        /// <summary>
        /// Replaces the main frame window images with white ones for the dark theme
        /// </summary>
        private void ApplyIcons()
        {
            bool whiteIcons = Settings.Default.whiteIcons;

            if (IsCurrentIconsWhite != whiteIcons)
            {
                IsCurrentIconsWhite = whiteIcons;

                // TOOL STRIP MENU ITEMS
                // File
                settingsToolStripMenuItem.Image = whiteIcons ? Resources.imgSettings_w : Resources.imgSettings;
                blacklistToolStripMenuItem.Image = whiteIcons ? Resources.imgBlacklist_w : Resources.imgBlacklist;
                exitToolStripMenuItem.Image = whiteIcons ? Resources.imgExit_w : Resources.imgExit;
                accountsToolStripMenuItem.Image = whiteIcons ? Resources.imgAccounts_w : Resources.imgAccounts;
                // Game
                pauseIdlingToolStripMenuItem.Image = whiteIcons ? Resources.imgPause_w : Resources.imgPause;
                resumeIdlingToolStripMenuItem.Image = whiteIcons ? Resources.imgPlay_w : Resources.imgPlay;
                skipGameToolStripMenuItem.Image = whiteIcons ? Resources.imgSkip_w : Resources.imgSkip;
                reloadBadgesToolStripMenuItem.Image = whiteIcons ? Resources.imgReload_w : Resources.imgReload;
                hourBoostToolStripMenuItem.Image = whiteIcons ? Resources.imgClock_w : Resources.imgClock;
                blacklistCurrentGameToolStripMenuItem.Image = whiteIcons ? Resources.imgBlacklist_w : Resources.imgBlacklist;
                // Help
                statisticsToolStripMenuItem.Image = whiteIcons ? Resources.imgStatistics_w : Resources.imgStatistics;
                checkForUpdatesToolStripMenuItem.Image = whiteIcons ? Resources.imgReload_w : Resources.imgReload;
                aboutToolStripMenuItem.Image = whiteIcons ? Resources.imgInfo_w : Resources.imgInfo;

                // STATUS
                // Handled in respective tick drawing functions

                // BUTTONS
                btnPause.Image = whiteIcons ? Resources.imgPauseSmall_w : Resources.imgPauseSmall;
                btnResume.Image = whiteIcons ? Resources.imgPlaySmall_w : Resources.imgPlaySmall;
                btnSkip.Image = whiteIcons ? Resources.imgSkipSmall_w : Resources.imgSkipSmall;

                // LOADING GIF
                picIdleStatus.Image = whiteIcons ? Resources.imgSpinInv : Resources.imgSpin;
                picReadingPage.Image = whiteIcons ? Resources.imgSpinInv : Resources.imgSpin;
            }
        }
        #endregion
    }
}

internal static class NativeMethods
{
    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    internal static extern ExecutionState SetThreadExecutionState(ExecutionState esFlags);
    [FlagsAttribute]
    internal enum ExecutionState : uint
    {
        EsAwaymodeRequired = 0x00000040,
        EsContinuous = 0x80000000,
        EsDisplayRequired = 0x00000002,
        EsSystemRequired = 0x00000001
    }
}