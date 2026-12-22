using System;
using System.Collections.ObjectModel;
using System.Windows.Media;

namespace ZombiesX.Launcher
{
    public sealed class PlayerRow
    {
        public string Name { get; set; }
        public bool IsHost { get; set; }
        public bool IsMe { get; set; }
        public bool Ready { get; set; }
        public bool MapOk { get; set; }
        public bool InGame { get; set; }
        public int Id { get; set; }
        public bool CanKick { get; set; }

        public string DisplayName => Name + (IsMe ? Loc.T("player.you") : "");
        public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name.Substring(0, 1).ToUpperInvariant();

        public string StateText =>
            Loc.T(IsHost ? "state.host" : InGame ? "state.ingame" : !MapOk ? "state.nomap" : Ready ? "state.ready" : "state.waiting");

        public Brush StateBrush =>
            IsHost ? Brushes.SteelBlue : InGame ? Res("Accent") : !MapOk ? Res("Warn") : Ready ? Res("Good") : Res("Line");

        static Brush Res(string key) => (Brush)System.Windows.Application.Current.Resources[key];
    }

    public sealed class ChatLine
    {
        public string From { get; set; }
        public string Text { get; set; }
        public string Time { get; set; } = DateTime.Now.ToString("HH:mm");
        public bool IsSystem => From == null;
        public string FromText => IsSystem ? "" : From + ":";
    }

    public sealed class LobbyVM : Observable
    {
        public ObservableCollection<SettingItem> Settings { get; } = new ObservableCollection<SettingItem>();
        public ObservableCollection<PlayerRow> Players { get; } = new ObservableCollection<PlayerRow>();
        public ObservableCollection<ChatLine> Chat { get; } = new ObservableCollection<ChatLine>();
        public ObservableCollection<MapEntry> Maps { get; } = new ObservableCollection<MapEntry>();

        bool isHost;
        public bool IsHost { get => isHost; set { Set(ref isHost, value); OnChanged(nameof(IsClient)); } }
        public bool IsClient => !IsHost;

        string title = "";
        public string Title { get => title; set => Set(ref title, value); }

        string subtitle = "";
        public string Subtitle { get => subtitle; set => Set(ref subtitle, value); }

        MapEntry selectedMap;
        public MapEntry SelectedMap { get => selectedMap; set => Set(ref selectedMap, value); }

        string mapTitle = "";
        public string MapTitle { get => mapTitle; set => Set(ref mapTitle, value); }

        string mapSubtitle = "";
        public string MapSubtitle { get => mapSubtitle; set => Set(ref mapSubtitle, value); }

        string mapStatus = "";
        public string MapStatus { get => mapStatus; set => Set(ref mapStatus, value); }

        Brush mapStatusBrush = Brushes.Gray;
        public Brush MapStatusBrush { get => mapStatusBrush; set => Set(ref mapStatusBrush, value); }

        bool showProgress;
        public bool ShowProgress { get => showProgress; set => Set(ref showProgress, value); }

        double progress;
        public double Progress { get => progress; set => Set(ref progress, value); }

        string status = "";
        public string Status { get => status; set => Set(ref status, value); }

        bool inGame;
        public bool InGame { get => inGame; set => Set(ref inGame, value); }

        bool ready;
        public bool Ready { get => ready; set { Set(ref ready, value); OnChanged(nameof(ReadyText)); } }
        public string ReadyText => Loc.T(Ready ? "ready.on" : "ready.off");

        bool canStart;
        public bool CanStart { get => canStart; set => Set(ref canStart, value); }

        bool canJoinGame;
        public bool CanJoinGame { get => canJoinGame; set => Set(ref canJoinGame, value); }

        bool canReady = true;
        public bool CanReady { get => canReady; set => Set(ref canReady, value); }

        string startText = Loc.T("start.game");
        public string StartText { get => startText; set => Set(ref startText, value); }

        int maxPlayers = 16;
        public int MaxPlayers { get => maxPlayers; set { Set(ref maxPlayers, value); OnChanged(nameof(MaxPlayersText)); } }
        public string MaxPlayersText => MaxPlayers.ToString();

        int capacity = 16;
        public int Capacity { get => capacity; set => Set(ref capacity, value); }

        string playersHeader = "";

        // texts that depend on the language
        public void Refresh()
        {
            OnChanged(nameof(ReadyText));
        }
        public string PlayersHeader { get => playersHeader; set => Set(ref playersHeader, value); }
    }
}
