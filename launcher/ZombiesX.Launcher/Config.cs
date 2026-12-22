using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace ZombiesX.Launcher
{
    // %APPDATA%\ZombiesX\launcher.json: what the player entered last time
    public sealed class Config
    {
        public static readonly string Dir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ZombiesX");

        static string FilePath => Path.Combine(Dir, "launcher.json");

        public string Language { get; set; } = "";   // "en" / "cs"; empty = ask on the first start
        public string PlayerName { get; set; } = Environment.UserName;
        public string LastHostAddress { get; set; } = "";
        public string LastMap { get; set; } = "nazi_zombie_prototype";
        public string LastMod { get; set; } = "";
        public int MaxPlayers { get; set; } = 16;
        public Dictionary<string, int> Settings { get; set; } = new Dictionary<string, int>();
        public string GameExe { get; set; } = "";        // the game's exe when the launcher isn't in its folder
        public string MapsDir { get; set; } = "";        // optional extra folder with zombie maps (mods)
        public bool HudAlive { get; set; }               // on-screen counters (each player's own choice)
        public bool HudLeft { get; set; }

        public static Config Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    return new JavaScriptSerializer().Deserialize<Config>(File.ReadAllText(FilePath)) ?? new Config();
            }
            catch (Exception e)
            {
                Log.Write("config: " + e.Message);
            }
            return new Config();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllText(FilePath, new JavaScriptSerializer().Serialize(this));
            }
            catch (Exception e)
            {
                Log.Write("config save: " + e.Message);
            }
        }
    }
}
