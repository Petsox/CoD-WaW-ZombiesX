using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Markup;

namespace ZombiesX.Launcher
{
    // English / Czech texts. XAML: {local:L key}; code: Loc.T("key", args).
    public sealed class Loc : INotifyPropertyChanged
    {
        public static Loc I { get; } = new Loc();

        public static readonly string[] Languages = { "en", "cs" };

        public string Lang { get; private set; } = "en";

        public event PropertyChangedEventHandler PropertyChanged;
        public static event Action LanguageChanged;

        public string this[string key] => T(key);

        public static void SetLanguage(string lang)
        {
            I.Lang = lang == "cs" ? "cs" : "en";
            I.PropertyChanged?.Invoke(I, new PropertyChangedEventArgs("Item[]"));
            LanguageChanged?.Invoke();
        }

        public static string T(string key, params object[] args)
        {
            if (!Strings.TryGetValue(key, out var s))
                return key;
            string text = I.Lang == "cs" ? s.cs : s.en;
            return args.Length == 0 ? text : string.Format(text, args);
        }

        static readonly Dictionary<string, (string en, string cs)> Strings = new Dictionary<string, (string, string)>
        {
            ["lang.title"] = ("Choose a language", "Vyber jazyk"),
            ["title.minimize"] = ("Minimize", "Minimalizovat"),
            ["title.close"] = ("Close", "Zavřít"),
            ["title.language"] = ("Language", "Jazyk"),

            ["start.tagline"] = ("World at War Nazi Zombies for more than four players", "Nazi Zombies z World at War pro víc než čtyři hráče"),
            ["start.name"] = ("YOUR NAME IN THE LOBBY", "TVOJE JMÉNO V LOBBY"),
            ["start.host"] = ("Host a game", "Hostovat hru"),
            ["start.host.sub"] = ("Create a lobby, pick a map and settings", "Založ lobby, vyber mapu a nastav hru"),
            ["start.join"] = ("Join a game", "Připojit se"),
            ["start.join.sub"] = ("Find a game on your network or enter an IP", "Najdi hru v síti nebo zadej IP hosta"),
            ["start.plain"] = ("Start the game normally (without the ZombiesX lobby)", "Spustit hru normálně (bez ZombiesX lobby)"),
            ["warn.noexe"] = ("Where is Call of Duty: World at War? Choose the game's exe (e.g. CoDWaW LanFixed.exe).",
                "Kde je Call of Duty: World at War? Vyber exe hry (třeba CoDWaW LanFixed.exe)."),
            ["warn.nodll"] = ("ZombiesX (d3d9.dll) is missing next to the launcher.", "Vedle launcheru chybí ZombiesX (d3d9.dll)."),
            ["settings.title"] = ("Launcher settings", "Nastavení launcheru"),
            ["settings.change"] = ("Change…", "Změnit…"),
            ["settings.game"] = ("Game", "Hra"),
            ["settings.game.choose"] = ("Choose the game…", "Vybrat hru…"),
            ["settings.game.none"] = ("not chosen", "nevybráno"),
            ["settings.game.filter"] = ("Call of Duty: World at War", "Call of Duty: World at War"),
            ["settings.game.notwaw"] = ("That isn't a World at War folder (main\\iw_00.iwd is missing).", "Tohle není složka World at War (chybí main\\iw_00.iwd)."),
            ["settings.game.hint"] = ("ZombiesX is copied next to the game while the launcher runs and removed again when it closes.",
                "ZombiesX se ke hře nakopíruje, když launcher běží, a po jeho zavření se zase odstraní."),
            ["settings.maps"] = ("Zombie maps folder", "Složka se zombie mapami"),
            ["settings.maps.default"] = ("Default", "Výchozí"),
            ["settings.maps.none"] = ("only the game's mods folders", "jen složky mods hry"),
            ["settings.maps.choose"] = ("The folder that holds the zombie maps (one folder per map, each with mod.ff)",
                "Složka se zombie mapami (pro každou mapu složka s mod.ff)"),
            ["settings.maps.hint"] = ("Optional. Maps are also looked for here, and maps downloaded from a host are saved here. The game reaches them through a link in its mods folder, which goes away with the launcher.",
                "Nepovinné. Mapy se hledají i tady a mapy stažené od hosta se ukládají sem. Hra je najde přes odkaz ve své složce mods, který zmizí s launcherem."),
            ["settings.hud"] = ("On-screen counters", "Počítadla na obrazovce"),
            ["settings.hud.alive"] = ("Zombies alive now", "Kolik zombíků právě žije"),
            ["settings.hud.left"] = ("Zombies left this round", "Kolik zombíků zbývá do konce kola"),
            ["settings.hud.hint"] = ("Only for you; every player chooses their own. Shown in the top-left corner.",
                "Jen pro tebe, každý hráč si je volí sám. Zobrazí se vlevo nahoře."),
            ["error.link"] = ("Couldn't link the map into the game's mods folder ({0}).", "Nepodařilo se připojit mapu do složky mods hry ({0})."),
            ["error.noexe"] = ("CoDWaW.exe is missing in the game folder.", "Ve složce hry chybí CoDWaW.exe."),

            ["common.back"] = ("Back", "Zpět"),
            ["browser.title"] = ("Games on your network", "Hry v síti"),
            ["browser.refresh"] = ("Search again", "Hledat znovu"),
            ["browser.empty"] = ("No games yet. Hosts show up by themselves, or enter an IP below.",
                "Zatím žádná hra. Hosté se objeví sami, nebo zadej IP níže."),
            ["browser.ip"] = ("HOST IP ADDRESS (e.g. over a VPN)", "IP ADRESA HOSTA (třeba přes VPN)"),
            ["browser.connect"] = ("Connect", "Připojit"),
            ["browser.searching"] = ("Searching all networks ({0})…", "Hledám hry ve všech sítích ({0})…"),
            ["browser.none"] = ("No host has answered yet. Still searching…", "Žádný host zatím neodpověděl. Hledám dál…"),
            ["browser.found"] = ("Games found: {0}. Double-click one to join.", "Nalezeno her: {0}. Dvojklikem se připojíš."),
            ["browser.connecting"] = ("Connecting to {0}…", "Připojuji se k {0}…"),
            ["browser.failed"] = ("Connection failed.", "Připojení se nepovedlo."),
            ["browser.thispc"] = ("this computer", "tento počítač"),
            ["found.otherversion"] = ("other version", "jiná verze"),
            ["found.ingame"] = ("in game", "ve hře"),
            ["found.lobby"] = ("in lobby", "v lobby"),
            ["join.fail"] = ("Could not connect to host {0}: {1}", "K hostovi {0} se nepodařilo připojit: {1}"),
            ["net.noanswer"] = ("Host {0} doesn't answer.", "Host {0} neodpovídá."),

            ["lobby.leave"] = ("Leave lobby", "Opustit lobby"),
            ["lobby.map"] = ("MAP", "MAPA"),
            ["lobby.settings"] = ("GAME SETTINGS", "NASTAVENÍ HRY"),
            ["lobby.defaults"] = ("Defaults", "Výchozí hodnoty"),
            ["lobby.clientnote"] = ("The host sets these. You can see what you'll play with.", "Nastavení určuje host. Vidíš, s čím se bude hrát."),
            ["lobby.maxplayers"] = ("Max players in the lobby", "Max. hráčů v lobby"),
            ["lobby.kick"] = ("Kick from the lobby", "Vyhodit z lobby"),
            ["lobby.chat"] = ("CHAT", "CHAT"),
            ["lobby.send"] = ("Send", "Odeslat"),
            ["lobby.join"] = ("Join the game", "Připojit do hry"),
            ["lobby.players"] = ("PLAYERS  {0} / {1}", "HRÁČI  {0} / {1}"),
            ["ready.off"] = ("I'm ready", "Jsem připraven"),
            ["ready.on"] = ("Ready ✓", "Připraven ✓"),
            ["start.game"] = ("Start game", "Spustit hru"),
            ["game.running"] = ("Game running", "Hra běží"),

            ["state.host"] = ("HOST", "HOST"),
            ["state.ingame"] = ("IN GAME", "VE HŘE"),
            ["state.nomap"] = ("NO MAP", "CHYBÍ MAPA"),
            ["state.ready"] = ("READY", "PŘIPRAVEN"),
            ["state.waiting"] = ("WAITING", "ČEKÁ"),
            ["player.you"] = ("  (you)", "  (ty)"),
            ["player.default"] = ("Player", "Hráč"),

            ["map.stock"] = ("stock map", "stock mapa"),
            ["map.custom"] = ("custom map · mods\\{0}", "custom mapa · mods\\{0}"),
            ["map.stockok"] = ("Stock map, everyone has it.", "Stock mapa, mají ji všichni."),
            ["map.preparing"] = ("Preparing the map files for players who don't have them…", "Připravuji soubory mapy pro hráče, kterým chybí…"),
            ["map.loadfail"] = ("Could not read the map files: {0}", "Soubory mapy se nepodařilo načíst: {0}"),
            ["map.shared"] = ("Custom map: {0} files, {1}. Players who don't have it download it from you.",
                "Custom mapa: {0} souborů, {1}. Hráči, kterým chybí, si ji stáhnou od tebe."),
            ["map.have"] = ("You have the map.", "Mapu máš."),
            ["map.nostock"] = ("You don't have this map (missing in zone). Stock maps can't be downloaded.",
                "Tuhle mapu nemáš (chybí v zone). Stock mapy se nestahují."),
            ["map.hostpreparing"] = ("The host is preparing the map files…", "Host připravuje soubory mapy…"),
            ["map.checking"] = ("Checking the map files…", "Kontroluji soubory mapy…"),
            ["map.checkfail"] = ("Map check failed: {0}", "Kontrola mapy selhala: {0}"),
            ["map.same"] = ("You have the same version of the map as the host.", "Mapu máš ve stejné verzi jako host."),
            ["map.missing"] = ("{0} map files missing ({1}). Downloading from the host…", "Chybí {0} souborů mapy ({1}). Stahuji od hosta…"),
            ["map.downloading"] = ("Downloading the map: {0} / {1}  ({2})", "Stahuji mapu: {0} / {1}  ({2})"),
            ["map.dlfail"] = ("Download failed: {0}", "Stahování selhalo: {0}"),
            ["map.downloaded"] = ("Map downloaded and verified.", "Mapa stažena a ověřena."),
            ["file.badpath"] = ("Invalid file path: {0}", "Neplatná cesta souboru: {0}"),
            ["file.notshared"] = ("The host doesn't share the file {0}.", "Host soubor {0} nesdílí."),
            ["file.lost"] = ("The connection to the host was lost.", "Spojení s hostem se přerušilo."),
            ["file.corrupt"] = ("The file {0} arrived damaged.", "Soubor {0} se stáhl poškozený."),

            ["close.confirm"] = ("The game is still running. If you close the launcher, new players won't see the lobby. Close it?",
                "Hra pořád běží. Když launcher zavřeš, noví hráči už lobby neuvidí. Zavřít?"),
            ["host.fail"] = ("Could not create the lobby ({0}). Is another launcher already hosting?",
                "Lobby se nepodařilo založit ({0}). Neběží už jiný launcher jako host?"),
            ["host.title"] = ("Your lobby", "Tvoje lobby"),
            ["host.subtitle"] = ("Players find you under “Join a game”. Your IP: {0}", "Hráči tě najdou v „Připojit se“. Tvoje IP: {0}"),
            ["host.status"] = ("Start the game when everyone is ready. Late players join the running game.",
                "Až budou všichni připraveni, spusť hru. Kdo přijde později, připojí se do běžící hry."),
            ["chat.created"] = ("Lobby created. Others see it in the game list on their network.",
                "Lobby založeno. Ostatní tě uvidí v seznamu her ve své síti."),
            ["chat.joined"] = ("{0} joined.", "{0} se připojil(a)."),
            ["chat.left"] = ("{0} left.", "{0} odešel(a)."),
            ["chat.hoststarts"] = ("The host is starting the game ({0}).", "Host spouští hru ({0})."),
            ["status.allready"] = ("Everyone is ready.", "Všichni jsou připraveni."),
            ["status.notready"] = ("Not ready: {0}. You can start anyway, they'll join later.",
                "Nepřipraveni: {0}. Hru můžeš spustit i tak, připojí se později."),
            ["host.starting"] = ("Starting the game… Players join as soon as the server is up.",
                "Spouštím hru… Hráči se připojí, jakmile naběhne server."),
            ["host.ended"] = ("The game has ended. You can start another one.", "Hra skončila. Můžeš spustit další."),
            ["host.noserver"] = ("The game server doesn't answer. Players can't join yet.", "Server hry neodpovídá. Hráči se zatím nemůžou připojit."),
            ["host.running"] = ("The game is running. Ready players are joining, others can join any time.",
                "Hra běží. Připravení hráči se připojují, ostatní můžou kdykoli přijít."),
            ["reject.version"] = ("You have a different ZombiesX launcher version than the host.", "Máš jinou verzi ZombiesX launcheru než host."),
            ["reject.full"] = ("The lobby is full.", "Lobby je plné."),
            ["reject.kicked"] = ("The host kicked you from the lobby.", "Host tě vyhodil z lobby."),
            ["client.lost"] = ("The connection to the host was lost.", "Spojení s hostem se přerušilo."),
            ["client.closed"] = ("The host closed the lobby.", "Host lobby zavřel."),

            ["client.title"] = ("Lobby", "Lobby"),
            ["client.titleof"] = ("{0}'s lobby", "Lobby hráče {0}"),
            ["client.subtitle"] = ("Host: {0}", "Host: {0}"),
            ["client.status"] = ("When you have the map, click “I'm ready”. Your game starts when the host starts it.",
                "Až budeš mít mapu, dej „Jsem připraven“. Hra se ti spustí, až ji host spustí."),
            ["client.running"] = ("The game is running.", "Hra běží."),
            ["client.canjoin"] = ("The game is already running, you can join.", "Hra už běží, můžeš se připojit."),
            ["client.needmap"] = ("The game is already running. You can join once you have the map.",
                "Hra už běží. Připojit se můžeš, až budeš mít mapu."),

            ["set.zx_zombie_health"] = ("Zombie health", "Životy zombíků"),
            ["set.zx_zombie_health.hint"] = ("Zombie (and dog) health compared to the normal game. 0 % = one hit.",
                "Životy zombíků (i psů) proti normální hře. 0 % = padnou na jednu ránu."),
            ["set.zx_player_health"] = ("Player health", "Životy hráčů"),
            ["set.zx_player_health.hint"] = ("Player health, Juggernog bonus included.", "Životy hráčů, včetně bonusu z Juggernogu."),
            ["set.zx_zombies_base"] = ("Zombies per round (first player)", "Zombíci za kolo (první hráč)"),
            ["set.zx_zombies_base.hint"] = ("Zombies per round for the first player (normally 24, grows with rounds).",
                "Kolik zombíků přijde za kolo pro prvního hráče (normálně 24, roste s koly)."),
            ["set.zx_zombies_per_player"] = ("Zombies per round (each further player)", "Zombíci za kolo (každý další hráč)"),
            ["set.zx_zombies_per_player.hint"] = ("Extra zombies per round for each further player (normally 6, grows with rounds).",
                "Kolik zombíků navíc přidá každý další hráč (normálně 6, roste s koly)."),
            ["set.zx_zombies_alive"] = ("Zombies alive at once", "Zombíků naživu najednou"),
            ["set.zx_zombies_alive.hint"] = ("How many zombies can be on the map at the same time (the stock game has 24). Past ~100 the game's script memory gets low and no more zombies spawn until some die.",
                "Kolik zombíků může být na mapě současně (původní hra má 24). Nad ~100 dochází paměť skriptů hry a další zombíci se objeví, až nějací umřou."),
            ["set.zx_zombie_speed"] = ("Zombie speed", "Rychlost zombíků"),
            ["set.zx_zombie_speed.hint"] = ("Normally zombies get faster every round. You can fix their speed instead.",
                "Normálně zombíci s každým kolem zrychlují. Můžeš jim rychlost pevně nastavit."),
            ["set.speed.0"] = ("By round (normal)", "Podle kola (normální)"),
            ["set.speed.1"] = ("Always walk", "Vždy chůze"),
            ["set.speed.2"] = ("Always run", "Vždy běh"),
            ["set.speed.3"] = ("Always sprint", "Vždy sprint"),
            ["set.zx_zombie_speed_scale"] = ("Speed-up per round", "Zrychlování s koly"),
            ["set.zx_zombie_speed_scale.hint"] = ("How fast zombies get faster with rounds (only with speed “By round”).",
                "Jak rychle zombíci s koly zrychlují (jen při rychlosti „Podle kola“)."),
            ["set.zx_zombie_animrate"] = ("Movement animation speed", "Rychlost animace pohybu"),
            ["set.zx_zombie_animrate.hint"] = ("Speeds up or slows down the zombies' movement itself.", "Zrychlí nebo zpomalí samotný pohyb zombíků."),
            ["set.zx_spawn_delay"] = ("Delay between spawns", "Prodleva mezi spawny"),
            ["set.zx_spawn_delay.hint"] = ("How quickly new zombies appear after each other. Less = faster.",
                "Jak rychle za sebou se objevují noví zombíci. Méně = rychleji."),
            ["set.zx_start_round"] = ("Starting round", "Startovní kolo"),
            ["set.zx_start_round.hint"] = ("The game starts at this round (health and speed as if the earlier rounds were played).",
                "Hra začne tímto kolem (životy a rychlost jako po odehraných kolech)."),
            ["set.zx_start_points"] = ("Starting points", "Startovní body"),
            ["set.zx_start_points.hint"] = ("Points every player starts with.", "Body, se kterými hráči začínají."),
            ["set.zx_points_scale"] = ("Points earned", "Získané body"),
            ["set.zx_points_scale.hint"] = ("Multiplier for points from hits and kills.", "Násobek bodů za zásahy a zabití."),
        };
    }

    // {local:L key}: a binding to the text, so it changes with the language
    public sealed class LExtension : MarkupExtension
    {
        public string Key { get; set; }

        public LExtension()
        {
        }

        public LExtension(string key)
        {
            Key = key;
        }

        public override object ProvideValue(IServiceProvider serviceProvider) =>
            new Binding("[" + Key + "]") { Source = Loc.I, Mode = BindingMode.OneWay }.ProvideValue(serviceProvider);
    }
}
