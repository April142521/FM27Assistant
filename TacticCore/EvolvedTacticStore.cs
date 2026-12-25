using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace FM27Assistant.TacticCore
{
    public static class EvolvedTacticStore
    {
        private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        public static void SaveState(string path, EvolvedTacticState state)
        {
            if (string.IsNullOrEmpty(path) || state == null) return;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string json = JsonSerializer.Serialize(state, JsonOpts);
            File.WriteAllText(path, json, Encoding.UTF8);
        }

        public static EvolvedTacticState LoadState(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                return JsonSerializer.Deserialize<EvolvedTacticState>(json, JsonOpts);
            }
            catch
            {
                return null;
            }
        }

        public static void SaveSnapshot(string path, SquadSnapshot snapshot)
        {
            if (string.IsNullOrEmpty(path) || snapshot == null) return;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string json = JsonSerializer.Serialize(snapshot, JsonOpts);
            File.WriteAllText(path, json, Encoding.UTF8);
        }

        public static SquadSnapshot LoadSnapshot(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                return JsonSerializer.Deserialize<SquadSnapshot>(json, JsonOpts);
            }
            catch
            {
                return null;
            }
        }
    }
}
