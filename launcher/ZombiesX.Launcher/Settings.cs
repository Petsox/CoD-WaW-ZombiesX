using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;

namespace ZombiesX.Launcher
{
    public abstract class Observable : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
                return false;
            field = value;
            OnChanged(name);
            return true;
        }

        protected void OnChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public sealed class SettingOption : Observable
    {
        public int Value { get; set; }
        public string LabelKey { get; set; }
        public string Label => Loc.T(LabelKey);
        public override string ToString() => Label;

        public SettingOption()
        {
            Loc.LanguageChanged += () => OnChanged(nameof(Label));
        }
    }

    // One host game setting (a zx_* dvar read by zombiesx/scripts/maps/_zombiemode_utility.gsc).
    public sealed class SettingItem : Observable
    {
        public string Key { get; set; }
        public string Label => Loc.T("set." + Key);
        public string Hint => Loc.T("set." + Key + ".hint");

        public SettingItem()
        {
            Loc.LanguageChanged += () =>
            {
                OnChanged(nameof(Label));
                OnChanged(nameof(Hint));
                OnChanged(nameof(ValueText));
            };
        }
        public int Min { get; set; }
        public int Max { get; set; }
        public int Default { get; set; }
        public int Step { get; set; } = 1;
        public string Unit { get; set; } = "";
        public List<SettingOption> Options { get; set; } // a choice instead of a slider

        public bool IsChoice => Options != null;
        public bool IsSlider => Options == null;

        int value;
        public int Value
        {
            get => value;
            set
            {
                int v = Math.Max(Min, Math.Min(Max, value));
                if (Set(ref this.value, v))
                {
                    OnChanged(nameof(ValueText));
                    OnChanged(nameof(SelectedOption));
                    OnChanged(nameof(IsChanged));
                }
            }
        }

        // the slider works with doubles
        public double SliderValue
        {
            get => Value;
            set
            {
                int v = (int)Math.Round(value / Step) * Step;
                Value = v;
                OnChanged(nameof(SliderValue));
            }
        }

        public SettingOption SelectedOption
        {
            get => Options?.FirstOrDefault(o => o.Value == Value);
            set
            {
                if (value != null)
                    Value = value.Value;
            }
        }

        public string ValueText => IsChoice ? SelectedOption?.Label : Value + Unit;
        public bool IsChanged => Value != Default;

        bool editable = true;
        public bool IsEditable { get => editable; set => Set(ref editable, value); }
    }

    public static class SettingDefs
    {
        public static List<SettingItem> Create(int capacity)
        {
            var list = new List<SettingItem>
            {
                new SettingItem { Key = "zx_zombie_health", Min = 0, Max = 500, Default = 100, Step = 5, Unit = " %", },
                new SettingItem { Key = "zx_player_health", Min = 10, Max = 1000, Default = 100, Step = 10, Unit = " %", },
                new SettingItem { Key = "zx_zombies_base", Min = 0, Max = 1000, Default = 24, Step = 1, },
                new SettingItem { Key = "zx_zombies_per_player", Min = 0, Max = 128, Default = 6, Step = 1, },
                new SettingItem { Key = "zx_zombies_alive", Min = 1, Max = 128, Default = 24, Step = 1, },
                new SettingItem { Key = "zx_zombie_speed", Min = 0, Max = 3, Default = 0,
                    Options = new List<SettingOption>
                    {
                        new SettingOption { Value = 0, LabelKey = "set.speed.0" },
                        new SettingOption { Value = 1, LabelKey = "set.speed.1" },
                        new SettingOption { Value = 2, LabelKey = "set.speed.2" },
                        new SettingOption { Value = 3, LabelKey = "set.speed.3" },
                    } },
                new SettingItem { Key = "zx_zombie_speed_scale", Min = 0, Max = 500, Default = 100, Step = 10, Unit = " %", },
                new SettingItem { Key = "zx_zombie_animrate", Min = 25, Max = 300, Default = 100, Step = 5, Unit = " %", },
                new SettingItem { Key = "zx_spawn_delay", Min = 0, Max = 500, Default = 100, Step = 5, Unit = " %", },
                new SettingItem { Key = "zx_start_round", Min = 1, Max = 100, Default = 1, Step = 1, },
                new SettingItem { Key = "zx_start_points", Min = 0, Max = 100000, Default = 500, Step = 250, },
                new SettingItem { Key = "zx_points_scale", Min = 0, Max = 1000, Default = 100, Step = 10, Unit = " %", },
            };
            foreach (var s in list)
                s.Value = s.Default;
            return list;
        }

        // only what differs from the stock game goes on the command line
        public static IEnumerable<KeyValuePair<string, int>> Changed(IEnumerable<SettingItem> items) =>
            items.Where(s => s.IsChanged).Select(s => new KeyValuePair<string, int>(s.Key, s.Value));
    }
}
