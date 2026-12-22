using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ZombiesX.Launcher.Net;

namespace ZombiesX.Launcher
{
    public partial class MainWindow : Window
    {
        readonly Config config;
        LobbyVM vm;
        LobbyHost host;
        LobbyClient client;
        LobbyState clientState;
        Process game;
        CancellationTokenSource mapCheck;
        string checkedMapKey;
        bool mapOk;
        readonly DispatcherTimer settingsPush = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        readonly DispatcherTimer browserRefresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        bool searching;

        // testing aids (command line): --ready, --test-start N, --game-args "..."
        bool testReady;
        int testStartPlayers;
        string testGameArgs = "";

        public MainWindow()
        {
            InitializeComponent();
            config = Config.Load();
            GameEnv.Init(Environment.GetCommandLineArgs(), config);
            NameBox.Text = config.PlayerName;
            AddressBox.Text = config.LastHostAddress;
            TitleSub.Text = "launcher " + typeof(MainWindow).Assembly.GetName().Version.ToString(3);

            Loc.SetLanguage(string.IsNullOrEmpty(config.Language) ? "en" : config.Language);
            Loc.LanguageChanged += OnLanguageChanged;
            OnLanguageChanged();
            if (string.IsNullOrEmpty(config.Language))
                ShowPage(LanguagePage);

            settingsPush.Tick += (s, e) =>
            {
                settingsPush.Stop();
                PushHostSettings();
            };
            browserRefresh.Tick += (s, e) => Search();
            Closing += OnClosing;
            ContentRendered += (s, e) => TestShot();
        }

        // Testing aid: "--page start|join|host --shot file.png [--quit]" opens a page, renders this
        // window (only the window, nothing else on screen) into a PNG and optionally quits.
        async void TestShot()
        {
            var args = Environment.GetCommandLineArgs();
            string Arg(string name)
            {
                int i = Array.IndexOf(args, name);
                return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
            }
            string page = Arg("--page"), shot = Arg("--shot"), join = Arg("--join");
            if (Arg("--name") != null)
                NameBox.Text = Arg("--name");
            if (Arg("--lang") != null)
            {
                Loc.SetLanguage(Arg("--lang"));
                if (LanguagePage.Visibility == Visibility.Visible)
                    ShowPage(StartPage);
            }
            testReady = Array.IndexOf(args, "--ready") >= 0;
            int.TryParse(Arg("--test-start") ?? "0", out testStartPlayers);
            testGameArgs = Arg("--game-args") ?? "";
            if (Array.IndexOf(args, "--test-install") >= 0)
            {
                // testing aid: copy ZombiesX into the game folder (+ link a map), list it, remove it
                Install.Ensure();
                if (Arg("--test-install") != null && !Arg("--test-install").StartsWith("--"))
                    GameEnv.PrepareModForTest(Arg("--test-install"));
                Log.Write("test-install: installed " + System.IO.File.ReadAllText(System.IO.Path.Combine(Config.Dir, "installed.json")));
                Install.Remove();
                Log.Write("test-install: removed, record left: " + System.IO.File.Exists(System.IO.Path.Combine(Config.Dir, "installed.json")));
                cleanedUp = true;
                Close();
                return;
            }
            if (page == "host")
            {
                Host_Click(this, null);
                var testMap = vm?.Maps.FirstOrDefault(m => m.Id == Arg("--map"));
                if (testMap != null)
                    vm.SelectedMap = testMap;
            }
            else if (page == "join")
                Join_Click(this, null);
            else if (page == "settings")
                Settings_Click(this, null);
            if (join != null)
            {
                ShowPage(BrowserPage);
                ConnectTo(join);
            }
            if (shot == null)
                return;
            int.TryParse(Arg("--shot-delay") ?? "3000", out int delay);
            await Task.Delay(delay);
            var root = (FrameworkElement)Content;
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            var bg = new DrawingVisual();
            using (var dc = bg.RenderOpen())
                dc.DrawRectangle(Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            bmp.Render(bg);
            bmp.Render(root);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using (var f = System.IO.File.Create(shot))
                enc.Save(f);
            if (Array.IndexOf(args, "--quit") >= 0)
                Close();
        }

        // ------------------------------------------------------------------ language

        void OnLanguageChanged()
        {
            var warnings = new List<string>();
            if (GameEnv.ExePath == null)
                warnings.Add(Loc.T("warn.noexe"));
            if (!GameEnv.HasZombiesX)
                warnings.Add(Loc.T("warn.nodll"));
            EnvWarning.Text = string.Join("\n", warnings);
            ChooseGameButton.Visibility = GameEnv.ExePath == null ? Visibility.Visible : Visibility.Collapsed;
            RefreshSettingsPage();
            LangEn.Content = new TextBlock { Text = "EN", Foreground = (Brush)FindResource(Loc.I.Lang == "en" ? "AccentHot" : "Muted"), FontWeight = FontWeights.SemiBold };
            LangCs.Content = new TextBlock { Text = "CZ", Foreground = (Brush)FindResource(Loc.I.Lang == "cs" ? "AccentHot" : "Muted"), FontWeight = FontWeights.SemiBold };

            // texts made in code: build them again
            if (vm == null)
                return;
            vm.Refresh();
            if (host != null)
            {
                vm.Title = Loc.T("host.title");
                vm.Subtitle = Loc.T("host.subtitle", string.Join(", ", Discovery.Adapters().Select(a => a.Address + " (" + a.Name + ")")));
                RefreshHostView();
            }
            else if (client != null)
            {
                vm.Subtitle = Loc.T("client.subtitle", client.HostAddress);
                if (clientState != null)
                    ApplyClientState(client, clientState);
                UpdateClientButtons();
            }
        }

        void SetLanguage(string lang)
        {
            config.Language = lang;
            config.Save();
            Loc.SetLanguage(lang);
        }

        void Language_Click(object sender, RoutedEventArgs e) => SetLanguage((string)((FrameworkElement)sender).Tag);

        void FirstLanguage_Click(object sender, RoutedEventArgs e)
        {
            SetLanguage((string)((FrameworkElement)sender).Tag);
            ShowPage(StartPage);
        }

        // ------------------------------------------------------------------ pages

        void ShowPage(UIElement page)
        {
            foreach (var p in new UIElement[] { LanguagePage, StartPage, BrowserPage, LobbyPage, SettingsPage })
                p.Visibility = p == page ? Visibility.Visible : Visibility.Collapsed;
            browserRefresh.IsEnabled = page == BrowserPage;
        }

        string PlayerName
        {
            get
            {
                string n = NameBox.Text.Trim();
                return n.Length == 0 ? Environment.UserName : n;
            }
        }

        void SaveName()
        {
            config.PlayerName = PlayerName;
            config.Save();
        }

        void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        void Close_Click(object sender, RoutedEventArgs e) => Close();

        bool cleanedUp;

        void OnClosing(object sender, CancelEventArgs e)
        {
            if (cleanedUp)
                return;
            if (host != null && game != null && !game.HasExited)
            {
                var r = MessageBox.Show(this, Loc.T("close.confirm"),
                    "ZombiesX", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (r != MessageBoxResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
            }
            LeaveLobby();
            SaveName();

            // ZombiesX goes out of the game folder again; the game still holds d3d9.dll while it
            // runs, so a running game is waited for (the window is gone already)
            var running = game;
            if (running != null && !running.HasExited && !Install.InGameFolder)
            {
                e.Cancel = true;
                Hide();
                Task.Run(() =>
                {
                    try
                    {
                        running.WaitForExit();
                    }
                    catch
                    {
                    }
                    Thread.Sleep(1000);
                    RemoveZombiesX();
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        cleanedUp = true;
                        Application.Current.Shutdown();
                    }));
                });
                return;
            }
            RemoveZombiesX();
            cleanedUp = true;
        }

        static void RemoveZombiesX()
        {
            try
            {
                Install.Remove();
            }
            catch (Exception ex)
            {
                Log.Write("cleanup: " + ex.Message);
            }
        }

        // ------------------------------------------------------------------ launcher settings

        UIElement pageBeforeSettings;

        void Settings_Click(object sender, RoutedEventArgs e)
        {
            if (SettingsPage.Visibility == Visibility.Visible)
                return;
            pageBeforeSettings = new UIElement[] { LanguagePage, StartPage, BrowserPage, LobbyPage }
                .FirstOrDefault(p => p.Visibility == Visibility.Visible) ?? StartPage;
            if (pageBeforeSettings == LanguagePage)
                pageBeforeSettings = StartPage;
            RefreshSettingsPage();
            ShowPage(SettingsPage);
        }

        void SettingsBack_Click(object sender, RoutedEventArgs e) => ShowPage(pageBeforeSettings ?? StartPage);

        void RefreshSettingsPage()
        {
            GamePathText.Text = GameEnv.ExePath ?? Loc.T("settings.game.none");
            MapsDirText.Text = GameEnv.MapsDir ?? Loc.T("settings.maps.none");
            HudAliveBox.IsChecked = config.HudAlive;
            HudLeftBox.IsChecked = config.HudLeft;
        }

        void ChooseGame_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = Loc.T("settings.game.choose"),
                Filter = Loc.T("settings.game.filter") + " (*.exe)|*.exe",
                CheckFileExists = true,
            };
            if (GameEnv.ExePath != null)
                dlg.InitialDirectory = GameEnv.GameDir;
            if (dlg.ShowDialog(this) != true)
                return;
            if (!File.Exists(Path.Combine(Path.GetDirectoryName(dlg.FileName), "main", "iw_00.iwd")))
            {
                Error(this, Loc.T("settings.game.notwaw"));
                return;
            }
            RemoveZombiesX();                               // from the previous game folder, if any
            GameEnv.SetGameExe(dlg.FileName);
            OnLanguageChanged();
        }

        void ChooseMapsDir_Click(object sender, RoutedEventArgs e)
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = Loc.T("settings.maps.choose") })
            {
                if (GameEnv.MapsDir != null)
                    dlg.SelectedPath = GameEnv.MapsDir;
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                    return;
                config.MapsDir = dlg.SelectedPath;
                config.Save();
            }
            RefreshSettingsPage();
        }

        void DefaultMapsDir_Click(object sender, RoutedEventArgs e)
        {
            config.MapsDir = "";
            config.Save();
            RefreshSettingsPage();
        }

        void Hud_Click(object sender, RoutedEventArgs e)
        {
            config.HudAlive = HudAliveBox.IsChecked == true;
            config.HudLeft = HudLeftBox.IsChecked == true;
            config.Save();
        }

        static void Error(Window owner, string text) =>
            MessageBox.Show(owner, text, "ZombiesX", MessageBoxButton.OK, MessageBoxImage.Warning);

        void Back_Click(object sender, RoutedEventArgs e) => ShowPage(StartPage);

        void PlainGame_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                GameEnv.StartPlain();
                Close();
            }
            catch (Exception ex)
            {
                Error(this, ex.Message);
            }
        }

        // ------------------------------------------------------------------ host

        void Host_Click(object sender, RoutedEventArgs e)
        {
            if (GameEnv.ExePath == null)
            {
                Error(this, EnvWarning.Text);
                return;
            }
            SaveName();
            vm = new LobbyVM { IsHost = true, Capacity = GameEnv.Capacity };
            vm.MaxPlayers = Math.Max(1, Math.Min(config.MaxPlayers, vm.Capacity));
            foreach (var s in SettingDefs.Create(vm.Capacity))
            {
                if (config.Settings.TryGetValue(s.Key, out int v))
                    s.Value = v;
                s.PropertyChanged += (o, a) =>
                {
                    if (a.PropertyName == nameof(SettingItem.Value))
                        settingsPush.Start();
                };
                vm.Settings.Add(s);
            }
            foreach (var m in GameEnv.FindMaps())
                vm.Maps.Add(m);

            try
            {
                host = new LobbyHost(PlayerName, vm.MaxPlayers);
            }
            catch (Exception ex)
            {
                Log.Write("host: " + ex);
                Error(this, Loc.T("host.fail", ex.Message));
                return;
            }
            host.StateChanged += () => Dispatcher.BeginInvoke(new Action(RefreshHostView));
            host.Chat += (from, text) => Dispatcher.BeginInvoke(new Action(() => AddChat(from, text)));

            vm.PropertyChanged += HostVmChanged;
            vm.SelectedMap = vm.Maps.FirstOrDefault(m => m.Id == config.LastMap && (m.Mod ?? "") == (config.LastMod ?? ""))
                ?? vm.Maps.FirstOrDefault();

            vm.Title = Loc.T("host.title");
            var ips = Discovery.Adapters().Select(a => a.Address + " (" + a.Name + ")");
            vm.Subtitle = Loc.T("host.subtitle", string.Join(", ", ips));
            vm.Status = Loc.T("host.status");
            DataContext = vm;
            ChatBox.Text = "";
            PushHostSettings();
            ShowPage(LobbyPage);
            AddChat(null, Loc.T("chat.created"));
            RefreshHostView();
        }

        void HostVmChanged(object sender, PropertyChangedEventArgs e)
        {
            if (host == null)
                return;
            if (e.PropertyName == nameof(LobbyVM.SelectedMap))
                OnHostMapChanged();
            else if (e.PropertyName == nameof(LobbyVM.MaxPlayers))
            {
                host.Update(s => s.MaxPlayers = vm.MaxPlayers);
                config.MaxPlayers = vm.MaxPlayers;
                config.Save();
            }
        }

        void OnHostMapChanged()
        {
            var map = vm.SelectedMap;
            if (map == null)
                return;
            config.LastMap = map.Id;
            config.LastMod = map.Mod ?? "";
            config.Save();

            mapCheck?.Cancel();
            host.Files.Share(null, null);
            host.Update(s =>
            {
                s.MapId = map.Id;
                s.MapMod = map.Mod ?? "";
                s.MapTitle = map.Title;
                s.MapFiles = new List<MapFile>();
                s.MapFilesReady = !map.IsCustom;
                foreach (var p in s.Players.Where(p => !p.IsHost))
                    p.MapOk = !map.IsCustom;
            });
            if (!map.IsCustom)
            {
                SetMapStatus(Loc.T("map.stockok"), "Good");
                return;
            }

            string dir = GameEnv.FindModDir(map.Mod);
            SetMapStatus(Loc.T("map.preparing"), "Muted");
            var cts = mapCheck = new CancellationTokenSource();
            Task.Run(() => MapFiles.Build(dir)).ContinueWith(t =>
            {
                if (cts.IsCancellationRequested || host == null)
                    return;
                if (t.IsFaulted)
                {
                    SetMapStatus(Loc.T("map.loadfail", t.Exception.InnerException.Message), "Warn");
                    return;
                }
                var files = t.Result;
                host.Files.Share(dir, files);
                host.Update(s =>
                {
                    s.MapFiles = files;
                    s.MapFilesReady = true;
                });
                SetMapStatus(Loc.T("map.shared", files.Count, MapFiles.FormatSize(files.Sum(f => f.Size))), "Good");

            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void SetMapStatus(string text, string brush)
        {
            vm.MapStatus = text;
            vm.MapStatusBrush = (Brush)FindResource(brush);
        }

        void PushHostSettings()
        {
            if (host == null || vm == null)
                return;
            var values = vm.Settings.ToDictionary(s => s.Key, s => s.Value);
            config.Settings = values;
            config.Save();
            host.Update(s => s.Settings = values);
        }

        void RefreshHostView()
        {
            if (host == null || vm == null)
                return;
            var players = host.PlayersSnapshot(out int max, out bool filesReady);
            vm.Players.Clear();
            foreach (var p in players)
                vm.Players.Add(new PlayerRow
                {
                    Id = p.Id, Name = p.Name, IsHost = p.IsHost, IsMe = p.IsHost, Ready = p.Ready, MapOk = p.MapOk,
                    InGame = p.InGame, CanKick = !p.IsHost,
                });
            vm.PlayersHeader = Loc.T("lobby.players", players.Count, max);
            bool running = game != null && !game.HasExited;
            vm.InGame = running;
            vm.CanStart = !running && vm.SelectedMap != null && filesReady;
            vm.StartText = running ? Loc.T("game.running") : Loc.T("start.game");
            if (!running && testStartPlayers > 0 && vm.CanStart && players.Count >= testStartPlayers &&
                players.All(p => p.IsHost || (p.Ready && p.MapOk)))
            {
                testStartPlayers = 0;
                Dispatcher.BeginInvoke(new Action(() => StartGame_Click(this, null)));
            }
            if (!running)
            {
                var notReady = players.Where(p => !p.IsHost && (!p.Ready || !p.MapOk)).Select(p => p.Name).ToList();
                vm.Status = notReady.Count == 0
                    ? Loc.T("status.allready")
                    : Loc.T("status.notready", string.Join(", ", notReady));
            }
        }

        void StartGame_Click(object sender, RoutedEventArgs e)
        {
            if (host == null || vm.SelectedMap == null)
                return;
            var map = vm.SelectedMap;
            try
            {
                game = GameEnv.Start(GameEnv.HostArgs(map, SettingDefs.Changed(vm.Settings)) + " " + testGameArgs);
            }
            catch (Exception ex)
            {
                Error(this, ex.Message);
                return;
            }
            var started = game;
            game.Exited += (s, a) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (game != started)
                    return;
                game = null;
                host?.Update(st =>
                {
                    st.InGame = false;
                    st.Players[0].InGame = false;
                });
                if (vm != null)
                    vm.Status = Loc.T("host.ended");
                RefreshHostView();
            }));
            host.Update(st => st.Players[0].InGame = true);
            vm.Status = Loc.T("host.starting");
            RefreshHostView();
            host.SendChat(null, Loc.T("chat.hoststarts", map.Title));

            Task.Run(() =>
            {
                var until = DateTime.UtcNow.AddMinutes(3);
                while (DateTime.UtcNow < until && !started.HasExited)
                {
                    if (ServerProbe.IsUp())
                        return true;
                    Thread.Sleep(1000);
                }
                return false;
            }).ContinueWith(t =>
            {
                if (host == null || game != started)
                    return;
                if (!t.Result)
                {
                    vm.Status = Loc.T("host.noserver");
                    return;
                }
                host.Update(st => st.InGame = true);
                host.Broadcast(new Msg("start"));
                vm.Status = Loc.T("host.running");
                RefreshHostView();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void Kick_Click(object sender, RoutedEventArgs e)
        {
            if (host != null && sender is FrameworkElement fe && fe.Tag is int id)
                host.Kick(id);
        }

        void ResetSettings_Click(object sender, RoutedEventArgs e)
        {
            foreach (var s in vm.Settings)
                s.Value = s.Default;
        }

        // ------------------------------------------------------------------ browser

        void Join_Click(object sender, RoutedEventArgs e)
        {
            if (GameEnv.ExePath == null)
            {
                Error(this, EnvWarning.Text);
                return;
            }
            SaveName();
            GamesList.ItemsSource = null;
            NoGames.Visibility = Visibility.Visible;
            ShowPage(BrowserPage);
            Search();
        }

        void Refresh_Click(object sender, RoutedEventArgs e) => Search();

        void Search()
        {
            if (searching)
                return;
            searching = true;
            BrowserInfo.Text = Loc.T("browser.searching", string.Join(", ", Discovery.Adapters().Select(a => a.Name)));
            Task.Run(() => Discovery.Search()).ContinueWith(t =>
            {
                searching = false;
                var selected = (GamesList.SelectedItem as FoundGame)?.Address;
                var games = t.IsFaulted ? new List<FoundGame>() : t.Result;
                GamesList.ItemsSource = games;
                GamesList.SelectedItem = games.FirstOrDefault(g => g.Address == selected);
                NoGames.Visibility = games.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                BrowserInfo.Text = games.Count == 0
                    ? Loc.T("browser.none")
                    : Loc.T("browser.found", games.Count);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void GamesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (GamesList.SelectedItem is FoundGame g)
                AddressBox.Text = g.Address;
        }

        void GamesList_DoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (GamesList.SelectedItem is FoundGame g)
                ConnectTo(g.Address);
        }

        void JoinAddress_Click(object sender, RoutedEventArgs e) => ConnectTo(AddressBox.Text.Trim());

        void AddressBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                ConnectTo(AddressBox.Text.Trim());
        }

        // ------------------------------------------------------------------ client

        void ConnectTo(string address)
        {
            if (string.IsNullOrWhiteSpace(address))
                return;
            config.LastHostAddress = address;
            config.Save();
            JoinButton.IsEnabled = false;
            BrowserInfo.Text = Loc.T("browser.connecting", address);
            string name = PlayerName;
            Task.Run(() => new LobbyClient(address, name)).ContinueWith(t =>
            {
                JoinButton.IsEnabled = true;
                if (t.IsFaulted)
                {
                    BrowserInfo.Text = Loc.T("browser.failed");
                    Error(this, Loc.T("join.fail", address, t.Exception.InnerException.Message));
                    return;
                }
                EnterClientLobby(t.Result);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void EnterClientLobby(LobbyClient c)
        {
            client = c;
            clientState = null;
            checkedMapKey = null;
            mapOk = false;
            vm = new LobbyVM { IsHost = false, Title = Loc.T("client.title"), Subtitle = Loc.T("client.subtitle", c.HostAddress), CanReady = false };
            foreach (var s in SettingDefs.Create(GameEnv.Capacity))
            {
                s.IsEditable = false;
                vm.Settings.Add(s);
            }
            vm.Status = Loc.T("client.status");
            DataContext = vm;
            ChatBox.Text = "";
            ShowPage(LobbyPage);

            c.StateReceived += st => Dispatcher.BeginInvoke(new Action(() => ApplyClientState(c, st)));
            c.Chat += (from, text) => Dispatcher.BeginInvoke(new Action(() => AddChat(from, text)));
            c.Started += () => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (client == c && vm.Ready && mapOk)
                    LaunchClientGame();
            }));
            c.Ended += reason => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (client != c)
                    return;
                LeaveLobby();
                ShowPage(BrowserPage);
                Search();
                Error(this, reason);
            }));
            c.Start();
        }

        void ApplyClientState(LobbyClient c, LobbyState st)
        {
            if (client != c || vm == null)
                return;
            clientState = st;
            vm.Title = Loc.T("client.titleof", st.HostName);
            foreach (var s in vm.Settings)
                if (st.Settings.TryGetValue(s.Key, out int v))
                    s.Value = v;
            vm.MapTitle = st.MapTitle;
            vm.MapSubtitle = string.IsNullOrEmpty(st.MapMod) ? Loc.T("map.stock") : Loc.T("map.custom", st.MapMod);

            vm.Players.Clear();
            foreach (var p in st.Players)
                vm.Players.Add(new PlayerRow
                {
                    Id = p.Id, Name = p.Name, IsHost = p.IsHost, IsMe = p.Id == c.MyId, Ready = p.Ready, MapOk = p.MapOk, InGame = p.InGame,
                });
            vm.PlayersHeader = Loc.T("lobby.players", st.Players.Count, st.MaxPlayers);
            vm.InGame = st.InGame;

            string key = st.MapId + "|" + st.MapMod + "|" + st.MapFilesReady + "|" + string.Join(",", st.MapFiles.Select(f => f.Hash));
            if (key != checkedMapKey)
            {
                checkedMapKey = key;
                CheckMap(st);
            }
            UpdateClientButtons();
        }

        void UpdateClientButtons()
        {
            if (testReady && mapOk && client != null && !vm.Ready)
            {
                testReady = false;
                Dispatcher.BeginInvoke(new Action(() => Ready_Click(this, null)));
            }
            bool running = game != null && !game.HasExited;
            vm.CanReady = mapOk;
            vm.CanJoinGame = clientState != null && clientState.InGame && mapOk && !running;
            if (running)
                vm.Status = Loc.T("client.running");
            else if (clientState != null && clientState.InGame)
                vm.Status = mapOk ? Loc.T("client.canjoin") : Loc.T("client.needmap");
        }

        void SetMapOk(bool ok)
        {
            mapOk = ok;
            client?.Send(new Msg("mapOk") { ["value"] = ok });
            if (!ok && vm.Ready)
            {
                vm.Ready = false;
                client?.Send(new Msg("ready") { ["value"] = false });
            }
            UpdateClientButtons();
        }

        void CheckMap(LobbyState st)
        {
            mapCheck?.Cancel();
            vm.ShowProgress = false;
            if (string.IsNullOrEmpty(st.MapMod))
            {
                bool have = GameEnv.FindMaps().Any(m => !m.IsCustom && m.Id == st.MapId);
                SetMapStatus(have ? Loc.T("map.have") : Loc.T("map.nostock"), have ? "Good" : "Warn");
                SetMapOk(have);
                return;
            }
            if (!st.MapFilesReady)
            {
                SetMapStatus(Loc.T("map.hostpreparing"), "Muted");
                SetMapOk(false);
                return;
            }

            SetMapOk(false);
            SetMapStatus(Loc.T("map.checking"), "Muted");
            string existing = GameEnv.FindModDir(st.MapMod);
            string target = existing ?? GameEnv.NewModDir(st.MapMod);
            var files = st.MapFiles;
            string hostAddress = client.HostAddress;
            var cts = mapCheck = new CancellationTokenSource();
            var ui = TaskScheduler.FromCurrentSynchronizationContext();

            Task.Run(() => MapFiles.Missing(files, existing), cts.Token).ContinueWith(t =>
            {
                if (cts.IsCancellationRequested)
                    return;
                if (t.IsFaulted)
                {
                    SetMapStatus(Loc.T("map.checkfail", t.Exception.InnerException.Message), "Warn");
                    return;
                }
                var missing = t.Result;
                if (missing.Count == 0)
                {
                    SetMapStatus(Loc.T("map.same"), "Good");
                    SetMapOk(true);
                    return;
                }
                long size = missing.Sum(f => f.Size);
                SetMapStatus(Loc.T("map.missing", missing.Count, MapFiles.FormatSize(size)), "Warn");
                vm.ShowProgress = true;
                vm.Progress = 0;
                var lastUi = DateTime.MinValue;
                Task.Run(() => MapFiles.Download(hostAddress, target, missing, (done, total, file) =>
                {
                    if ((DateTime.UtcNow - lastUi).TotalMilliseconds < 150 && done < total)
                        return;
                    lastUi = DateTime.UtcNow;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (cts.IsCancellationRequested)
                            return;
                        vm.Progress = total == 0 ? 1 : done / (double)total;
                        vm.MapStatus = Loc.T("map.downloading", MapFiles.FormatSize(done), MapFiles.FormatSize(total), file);
                    }));
                }, cts.Token), cts.Token).ContinueWith(d =>
                {
                    if (cts.IsCancellationRequested)
                        return;
                    vm.ShowProgress = false;
                    if (d.IsFaulted)
                    {
                        Log.Write("download: " + d.Exception.InnerException);
                        SetMapStatus(Loc.T("map.dlfail", d.Exception.InnerException.Message), "Warn");
                        checkedMapKey = null; // retried with the next state
                        return;
                    }
                    SetMapStatus(Loc.T("map.downloaded"), "Good");
                    SetMapOk(true);
                }, ui);
            }, ui);
        }

        void Ready_Click(object sender, RoutedEventArgs e)
        {
            if (client == null)
                return;
            vm.Ready = !vm.Ready;
            client.Send(new Msg("ready") { ["value"] = vm.Ready });
            if (vm.Ready && clientState != null && clientState.InGame && (game == null || game.HasExited))
                LaunchClientGame();
        }

        void JoinGame_Click(object sender, RoutedEventArgs e) => LaunchClientGame();

        void LaunchClientGame()
        {
            if (client == null || clientState == null || !mapOk || (game != null && !game.HasExited))
                return;
            var map = new MapEntry { Id = clientState.MapId, Mod = clientState.MapMod, Title = clientState.MapTitle };
            try
            {
                game = GameEnv.Start(GameEnv.ClientArgs(map, client.HostAddress) + " " + testGameArgs);
            }
            catch (Exception ex)
            {
                Error(this, ex.Message);
                return;
            }
            var started = game;
            var c = client;
            c.Send(new Msg("inGame") { ["value"] = true });
            game.Exited += (s, a) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (game == started)
                    game = null;
                if (client == c)
                {
                    c.Send(new Msg("inGame") { ["value"] = false });
                    UpdateClientButtons();
                }
            }));
            UpdateClientButtons();
        }

        // ------------------------------------------------------------------ shared lobby

        void LeaveLobby_Click(object sender, RoutedEventArgs e)
        {
            bool wasClient = client != null;
            LeaveLobby();
            if (wasClient)
            {
                ShowPage(BrowserPage);
                Search();
            }
            else
                ShowPage(StartPage);
        }

        void LeaveLobby()
        {
            mapCheck?.Cancel();
            settingsPush.Stop();
            var h = host;
            var c = client;
            host = null;
            client = null;
            h?.Dispose();
            c?.Dispose();
        }

        void AddChat(string from, string text)
        {
            if (vm == null)
                return;
            vm.Chat.Add(new ChatLine { From = from, Text = text });
            while (vm.Chat.Count > 300)
                vm.Chat.RemoveAt(0);
            if (ChatList.Items.Count > 0)
                ChatList.ScrollIntoView(ChatList.Items[ChatList.Items.Count - 1]);
        }

        void SendChat()
        {
            string text = ChatBox.Text.Trim();
            if (text.Length == 0)
                return;
            ChatBox.Text = "";
            if (host != null)
                host.SendChat(PlayerName, text);
            else
                client?.Send(new Msg("chat") { ["text"] = text });
        }

        void SendChat_Click(object sender, RoutedEventArgs e) => SendChat();

        void ChatBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                SendChat();
        }
    }
}
