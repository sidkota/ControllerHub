using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ControllerHub.Models;

namespace ControllerHub.Services
{
    public sealed record ColorwayOption(string Key, string DisplayName, string AccentHex, string RelativePngPath);

    public static class ControllerColorCatalog
    {
        private static readonly Dictionary<ControllerKind, IReadOnlyList<ColorwayOption>> OptionsByKind = new()
        {
            [ControllerKind.DualSense] = new[]
            {
                Opt("DualSense", "white", "White", "#E2E8F0"),
                Opt("DualSense", "midnight_black", "Midnight Black", "#334155"),
                Opt("DualSense", "cosmic_red", "Cosmic Red", "#BE123C"),
                Opt("DualSense", "starlight_blue", "Starlight Blue", "#0EA5E9"),
                Opt("DualSense", "galactic_purple", "Galactic Purple", "#7C3AED"),
                Opt("DualSense", "nova_pink", "Nova Pink", "#EC4899"),
                Opt("DualSense", "grey_camouflage", "Grey Camouflage", "#64748B"),
                Opt("DualSense", "volcanic_red", "Volcanic Red", "#DC2626"),
                Opt("DualSense", "cobalt_blue", "Cobalt Blue", "#2563EB"),
                Opt("DualSense", "sterling_silver", "Sterling Silver", "#94A3B8"),
                Opt("DualSense", "chroma_pearl", "Chroma Pearl", "#F1F5F9"),
                Opt("DualSense", "chroma_teal", "Chroma Teal", "#14B8A6"),
                Opt("DualSense", "30th_anniversary", "30th Anniversary", "#9CA3AF"),
                Opt("DualSense", "death_stranding_2", "Death Stranding 2", "#F97316"),
                Opt("DualSense", "flare_orange", "Flare Orange", "#EA580C"),
                Opt("DualSense", "emerald_green", "Emerald Green", "#10B981"),
                Opt("DualSense", "graphite_gray", "Graphite Gray", "#475569"),
                Opt("DualSense", "gta_vi_black", "GTA VI Black", "#1E293B"),
                Opt("DualSense", "gta_vi_white", "GTA VI White", "#CBD5E1"),
            },
            [ControllerKind.DualSenseEdge] = new[]
            {
                Opt("DualSenseEdge", "white", "White", "#E2E8F0"),
                Opt("DualSenseEdge", "midnight_black", "Midnight Black", "#334155"),
            },
            [ControllerKind.DualShock4] = new[]
            {
                Opt("DualShock4", "jet_black", "Jet Black", "#334155"),
                Opt("DualShock4", "glacier_white", "Glacier White", "#E2E8F0"),
                Opt("DualShock4", "magma_red", "Magma Red", "#DC2626"),
                Opt("DualShock4", "wave_blue", "Wave Blue", "#2563EB"),
            },
            [ControllerKind.XboxSeries] = new[]
            {
                Opt("XboxSeries", "carbon_black", "Carbon Black", "#334155"),
                Opt("XboxSeries", "robot_white", "Robot White", "#E2E8F0"),
                Opt("XboxSeries", "shock_blue", "Shock Blue", "#0284C7"),
                Opt("XboxSeries", "pulse_red", "Pulse Red", "#DC2626"),
                Opt("XboxSeries", "electric_volt", "Electric Volt", "#A3E635"),
                Opt("XboxSeries", "velocity_green", "Velocity Green", "#22C55E"),
                Opt("XboxSeries", "deep_pink", "Deep Pink", "#EC4899"),
                Opt("XboxSeries", "astral_purple", "Astral Purple", "#7C3AED"),
                Opt("XboxSeries", "aqua_shift", "Aqua Shift", "#06B6D4"),
                Opt("XboxSeries", "lunar_shift", "Lunar Shift", "#CBD5E1"),
                Opt("XboxSeries", "stellar_shift", "Stellar Shift", "#6366F1"),
                Opt("XboxSeries", "gold_shadow", "Gold Shadow", "#D97706"),
                Opt("XboxSeries", "stormcloud_vapor", "Stormcloud Vapor", "#1E3A8A"),
                Opt("XboxSeries", "dream_vapor", "Dream Vapor", "#F472B6"),
                Opt("XboxSeries", "nocturnal_vapor", "Nocturnal Vapor", "#059669"),
                Opt("XboxSeries", "fire_vapor", "Fire Vapor", "#EA580C"),
                Opt("XboxSeries", "sky_cipher", "Sky Cipher", "#38BDF8"),
                Opt("XboxSeries", "ghost_cipher", "Ghost Cipher", "#94A3B8"),
                Opt("XboxSeries", "pulse_cipher", "Pulse Cipher", "#EF4444"),
                Opt("XboxSeries", "20th_anniversary", "20th Anniversary", "#10B981"),
                Opt("XboxSeries", "starfield", "Starfield", "#F8FAFC"),
                Opt("XboxSeries", "forza_horizon_5", "Forza Horizon 5", "#FACC15"),
            },
            [ControllerKind.XboxElite2] = new[]
            {
                Opt("XboxElite2", "black", "Elite Series 2 Black", "#334155"),
                Opt("XboxElite2", "core_white", "Core White", "#E2E8F0"),
                Opt("XboxElite2", "core_red", "Core Red", "#DC2626"),
                Opt("XboxElite2", "core_blue", "Core Blue", "#2563EB"),
                Opt("XboxElite2", "halo_infinite", "Halo Infinite", "#15803D"),
            },
            [ControllerKind.XboxOne] = new[]
            {
                Opt("XboxOne", "black", "Black", "#334155"),
                Opt("XboxOne", "white", "White", "#E2E8F0"),
                Opt("XboxOne", "phantom_black", "Phantom Black", "#475569"),
                Opt("XboxOne", "phantom_white", "Phantom White", "#CBD5E1"),
                Opt("XboxOne", "phantom_magenta", "Phantom Magenta", "#DB2777"),
            },
        };

        // Sony serial code [4..6] mapping from dualsense-tester ds.type.ts
        private static readonly Dictionary<string, string> DualSenseSerialMap = new(StringComparer.OrdinalIgnoreCase)
        {
            ["00"] = "white",
            ["01"] = "midnight_black",
            ["02"] = "cosmic_red",
            ["03"] = "nova_pink",
            ["04"] = "galactic_purple",
            ["05"] = "starlight_blue",
            ["06"] = "grey_camouflage",
            ["07"] = "volcanic_red",
            ["08"] = "sterling_silver",
            ["09"] = "cobalt_blue",
            ["10"] = "chroma_teal",
            ["11"] = "cobalt_blue", // chroma_indigo fallback
            ["12"] = "chroma_pearl",
            ["13"] = "cosmic_red",
            ["30"] = "30th_anniversary",
        };

        private static ColorwayOption Opt(string folder, string key, string displayName, string accentHex)
            => new(key, displayName, accentHex, Path.Combine("Assets", "Controllers", folder, $"{key}.png"));

        public static string? MapDualSenseSerialCodeToColorKey(string serialCode)
            => DualSenseSerialMap.TryGetValue(serialCode, out var key) ? key : null;

        public static IReadOnlyList<ColorwayOption> GetOptionsForKind(ControllerKind kind)
        {
            if (OptionsByKind.TryGetValue(kind, out var list))
                return list;
            return OptionsByKind[ControllerKind.XboxSeries];
        }

        public static ColorwayOption ResolveOption(ControllerKind kind, string? preferredKey)
        {
            var options = GetOptionsForKind(kind);
            if (!string.IsNullOrWhiteSpace(preferredKey))
            {
                var found = options.FirstOrDefault(o => string.Equals(o.Key, preferredKey, StringComparison.OrdinalIgnoreCase));
                if (found != null)
                    return found;
            }
            return options[0];
        }

        public static string? ResolveImageFullPath(ControllerKind kind, string? preferredKey)
        {
            var opt = ResolveOption(kind, preferredKey);
            var full = Path.Combine(AppContext.BaseDirectory, opt.RelativePngPath);
            if (File.Exists(full))
                return full;

            var fallback = Path.Combine(AppContext.BaseDirectory, GetOptionsForKind(kind)[0].RelativePngPath);
            return File.Exists(fallback) ? fallback : null;
        }
    }
}
