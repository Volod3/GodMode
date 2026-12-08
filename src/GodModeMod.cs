using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using MSCLoader;
using UnityEngine;

namespace GodMode
{
    /// <summary>
    /// God mode лише для локального гравця. Мод нічого не шле в мережу: чіпає тільки локальні FSM смерті,
    /// тож в мультиплеєрі це діє тільки на тебе.
    ///
    /// Принцип: знаходимо PlayMaker FSM смерті (на PLAYER або з "death" у назві), і якщо такий FSM
    /// переходить у стан смерті, одразу повертаємо його в початковий стан.
    /// </summary>
    public class GodModeMod : Mod
    {
        public override string ID => "GodMode";
        public override string Name => "God Mode";
        public override string Author => "volod3";
        public override string Version => "0.1.0";
        public override string Description => "Invincibility for you only (does not affect other players in multiplayer).";

        private SettingsCheckBox god;
        private readonly List<PlayMakerFSM> guards = new List<PlayMakerFSM>();
        private float nextScan;
        private bool wasOn;

        public override void ModSetup()
        {
            SetupFunction(Setup.ModSettings, Mod_Settings);
            SetupFunction(Setup.Update, Mod_Update);
        }

        private void Mod_Settings()
        {
            god = Settings.AddCheckBox("godMode", "God mode (only for you)", false);
            Settings.AddButton("Log player / death FSMs to console", LogFsms);
        }

        private void Mod_Update()
        {
            if (god == null || !god.GetValue()) { wasOn = false; return; }

            if (!wasOn)
            {
                wasOn = true;
                nextScan = 0f;
                lastCount = -1;
                ModConsole.Print("[GodMode] ON");
            }

            if (Time.time >= nextScan)
            {
                nextScan = Time.time + 5f;
                Scan();
            }

            for (int i = 0; i < guards.Count; i++)
            {
                PlayMakerFSM f = guards[i];
                if (f == null) continue;
                string state = f.ActiveStateName;
                if (state != null && IsDeathState(state)) Revive(f);
            }
        }

        // ---------- пошук FSM смерті ----------

        private static bool IsDeathState(string state)
        {
            string s = state.ToLowerInvariant();
            return s.Contains("death") || s.Contains("dead") || s.Contains("dying") || s == "die";
        }

        private static bool HasDeathState(PlayMakerFSM f)
        {
            var states = f.FsmStates;
            for (int i = 0; i < states.Length; i++)
                if (IsDeathState(states[i].Name)) return true;
            return false;
        }

        private static bool UnderPlayerOrDeath(Transform t)
        {
            while (t != null)
            {
                string n = t.name.ToLowerInvariant();
                if (n == "player" || n.Contains("death")) return true;
                t = t.parent;
            }
            return false;
        }

        private int lastCount = -1, emptyScans;

        private void AddFrom(PlayMakerFSM[] list, bool requireDeathName)
        {
            for (int i = 0; i < list.Length; i++)
            {
                PlayMakerFSM f = list[i];
                if (f == null || !HasDeathState(f)) continue;
                if (requireDeathName && !f.FsmName.ToLowerInvariant().Contains("death")) continue;
                if (!guards.Contains(f)) guards.Add(f);
            }
        }

        // Дешевий пошук: лише FSM під PLAYER та Systems/Death. Повне сканування сцени лише як запасний варіант.
        private void Scan()
        {
            guards.Clear();

            GameObject player = GameObject.Find("PLAYER");
            if (player != null) AddFrom(player.GetComponentsInChildren<PlayMakerFSM>(true), false);

            GameObject death = GameObject.Find("Systems/Death");
            if (death != null) AddFrom(death.GetComponentsInChildren<PlayMakerFSM>(true), false);

            if (guards.Count == 0 && (emptyScans++ % 4) == 0)
            {
                UnityEngine.Object[] all = UnityEngine.Object.FindObjectsOfType(typeof(PlayMakerFSM));
                for (int i = 0; i < all.Length; i++)
                {
                    PlayMakerFSM f = all[i] as PlayMakerFSM;
                    if (f != null && HasDeathState(f) && f.FsmName.ToLowerInvariant().Contains("death")) guards.Add(f);
                }
            }

            if (guards.Count != lastCount)
            {
                lastCount = guards.Count;
                ModConsole.Print("[GodMode] guarding " + guards.Count + " death FSM(s)");
            }
        }

        // PlayMaker тут не дає публічного SetState, тому викликаємо його рефлексією
        private static void Revive(PlayMakerFSM f)
        {
            var states = f.FsmStates;
            if (states == null || states.Length == 0) return;
            string target = states[0].Name;

            object fsm = f.Fsm;
            MethodInfo m = fsm.GetType().GetMethod("SetState",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(string) }, null);
            if (m != null) { m.Invoke(fsm, new object[] { target }); return; }

            MethodInfo sw = fsm.GetType().GetMethod("SwitchState",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { states[0].GetType() }, null);
            if (sw != null) sw.Invoke(fsm, new object[] { states[0] });
        }

        // ---------- діагностика: що знайшов мод ----------

        private static string PathOf(Transform t)
        {
            string p = t.name;
            while (t.parent != null) { t = t.parent; p = t.name + "/" + p; }
            return p;
        }

        private void LogFsms()
        {
            UnityEngine.Object[] all = UnityEngine.Object.FindObjectsOfType(typeof(PlayMakerFSM));
            int shown = 0;
            for (int i = 0; i < all.Length && shown < 80; i++)
            {
                PlayMakerFSM f = all[i] as PlayMakerFSM;
                if (f == null) continue;
                bool hit = f.FsmName.ToLowerInvariant().Contains("death") || UnderPlayerOrDeath(f.transform);
                if (!hit) continue;

                StringBuilder sb = new StringBuilder();
                var states = f.FsmStates;
                for (int k = 0; k < states.Length && k < 12; k++) sb.Append(states[k].Name).Append(", ");
                ModConsole.Print("[GodMode] " + PathOf(f.transform) + " :: " + f.FsmName + " [" + f.ActiveStateName + "] states: " + sb);
                shown++;
            }
            ModConsole.Print("[GodMode] listed " + shown + " FSM(s)");
        }
    }
}
