using System;
using System.Collections.Generic;
using System.Text;
using MSCLoader;
using HutongGames.PlayMaker;
using UnityEngine;

namespace GodMode
{
    /// <summary>
    /// God mode лише для локального гравця. Мод нічого не шле в мережу: чіпає тільки локальні FSM смерті.
    ///
    /// У грі смерть обробляють PlayMaker FSM з назвою "Death" (PLAYER/.../FPSCamera, DriverHeadPivot кожного
    /// транспорту, септик, BeeDeath). Назви їхніх станів нейтральні ("State 1"), тому шукаємо саме за назвою FSM.
    /// Кожному такому FSM прибираємо всі переходи, крім автоматичного FINISHED (і всі глобальні переходи),
    /// тож жодна подія смерті не може його запустити. Коли режим вимикається, переходи повертаються.
    /// Додатково глобальні змінні PlayerBurns і PlayerAllergy тримаємо на нулі.
    /// </summary>
    public class GodModeMod : Mod
    {
        public override string ID => "GodMode";
        public override string Name => "God Mode";
        public override string Author => "volod3";
        public override string Version => "0.5.0";
        public override string Description => "Invincibility for you only (does not affect other players in multiplayer).";

        private sealed class Guard
        {
            public PlayMakerFSM Fsm;
            public readonly Dictionary<FsmState, FsmTransition[]> SavedStates = new Dictionary<FsmState, FsmTransition[]>();
            public FsmTransition[] SavedGlobal;
            public bool HasSavedGlobal;
        }

        // FSM смерті від удару (DriverHeadPivot транспорту): не відрізаємо, а не даємо зламатися шарніру голови
        private sealed class Head
        {
            public PlayMakerFSM Fsm;
            public float OrigHeadForce = float.NaN;
        }

        private readonly List<Head> heads = new List<Head>();
        private readonly Dictionary<Joint, float[]> joints = new Dictionary<Joint, float[]>();
        private float origGlobalHeadForce = float.NaN;
        private float nextHeads;

        private SettingsCheckBox god;
        private readonly List<Guard> guards = new List<Guard>();
        private bool armed;
        private float nextScan, nextVars;
        private int lastCount = -1;
        private FsmFloat burns, allergy;

        public override void ModSetup()
        {
            SetupFunction(Setup.OnLoad, Mod_OnLoad);
            SetupFunction(Setup.ModSettings, Mod_Settings);
            SetupFunction(Setup.Update, Mod_Update);
        }

        private void Mod_Settings()
        {
            god = Settings.AddCheckBox("godMode", "God mode (only for you)", true);
            Settings.AddButton("Log player / death FSMs to console", LogFsms);
        }

        private void Mod_OnLoad()
        {
            guards.Clear();
            heads.Clear();
            joints.Clear();
            origGlobalHeadForce = float.NaN;
            armed = false;
            nextScan = 0f;
            lastCount = -1;
            burns = null;
            allergy = null;
        }

        private void Mod_Update()
        {
            if (god == null || !god.GetValue())
            {
                if (armed) { DisarmAll(); armed = false; ModConsole.Print("[GodMode] OFF"); }
                return;
            }

            if (!armed)
            {
                armed = true;
                nextScan = 0f;
                ModConsole.Print("[GodMode] ON");
            }

            float now = Time.time;

            // пошук нових FSM смерті (з'являються разом із транспортом) раз на 8 с, без щокадрової роботи
            if (now >= nextScan)
            {
                nextScan = now + 5f;
                Scan();
            }

            if (now >= nextHeads)
            {
                nextHeads = now + 1f;
                KeepHeads();
            }

            if (now >= nextVars)
            {
                nextVars = now + 0.5f;
                KeepVars();
            }
        }

        private void KeepVars()
        {
            if (burns == null) burns = FsmVariables.GlobalVariables.FindFsmFloat("PlayerBurns");
            if (allergy == null) allergy = FsmVariables.GlobalVariables.FindFsmFloat("PlayerAllergy");
            if (burns != null && burns.Value > 0f) burns.Value = 0f;
            if (allergy != null && allergy.Value > 0f) allergy.Value = 0f;
        }

        // шарнір голови не має ламатися: HeadForce (змінна) і breakForce/breakTorque шарніра -> нескінченність
        private void KeepHeads()
        {
            FsmFloat ghf = FsmVariables.GlobalVariables.FindFsmFloat("HeadForce");
            if (ghf != null)
            {
                if (float.IsNaN(origGlobalHeadForce)) origGlobalHeadForce = ghf.Value;
                if (ghf.Value < 1e8f) ghf.Value = 1e9f;
            }

            for (int i = heads.Count - 1; i >= 0; i--)
            {
                Head h = heads[i];
                if (h.Fsm == null) { heads.RemoveAt(i); continue; }

                FsmFloat hf = h.Fsm.FsmVariables.FindFsmFloat("HeadForce");
                if (hf != null)
                {
                    if (float.IsNaN(h.OrigHeadForce)) h.OrigHeadForce = hf.Value;
                    if (hf.Value < 1e8f) hf.Value = 1e9f;
                }

                Joint[] js = h.Fsm.GetComponentsInChildren<Joint>(true);
                for (int k = 0; k < js.Length; k++)
                {
                    Joint j = js[k];
                    if (j == null) continue;
                    if (!joints.ContainsKey(j)) joints[j] = new float[] { j.breakForce, j.breakTorque };
                    if (!float.IsInfinity(j.breakForce)) j.breakForce = float.PositiveInfinity;
                    if (!float.IsInfinity(j.breakTorque)) j.breakTorque = float.PositiveInfinity;
                }
            }
        }

        private bool HeadKnown(PlayMakerFSM f)
        {
            for (int i = 0; i < heads.Count; i++) if (heads[i].Fsm == f) return true;
            return false;
        }

        // ---------- пошук FSM смерті ----------

        private static bool IsDeathFsm(PlayMakerFSM f)
        {
            string n = f.FsmName;
            return n != null && n.IndexOf("death", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private bool Known(PlayMakerFSM f)
        {
            for (int i = 0; i < guards.Count; i++) if (guards[i].Fsm == f) return true;
            return false;
        }

        private void Scan()
        {
            for (int i = guards.Count - 1; i >= 0; i--)
                if (guards[i].Fsm == null) guards.RemoveAt(i);

            UnityEngine.Object[] all = UnityEngine.Object.FindObjectsOfType(typeof(PlayMakerFSM));
            for (int i = 0; i < all.Length; i++)
            {
                PlayMakerFSM f = all[i] as PlayMakerFSM;
                if (f == null || !IsDeathFsm(f)) continue;
                if (f.gameObject.name == "DriverHeadPivot")
                {
                    if (!HeadKnown(f)) heads.Add(new Head { Fsm = f });
                    continue;
                }
                if (Known(f)) continue;
                Guard g = new Guard { Fsm = f };
                Arm(g);
                guards.Add(g);
            }

            if (guards.Count + heads.Count != lastCount)
            {
                lastCount = guards.Count + heads.Count;
                ModConsole.Print("[GodMode] guarding " + guards.Count + " death FSM(s), " + heads.Count + " vehicle head joint(s)");
            }
        }

        // ---------- озброєння / роззброєння ----------

        // лишаємо лише автоматичний перехід FINISHED; усі події (смерть) відрізаємо
        private static FsmTransition[] KeepFinishedOnly(FsmTransition[] src)
        {
            if (src == null || src.Length == 0) return src;
            List<FsmTransition> keep = new List<FsmTransition>(src.Length);
            for (int i = 0; i < src.Length; i++)
            {
                FsmEvent ev = src[i].FsmEvent;
                if (ev != null && ev.Name == "FINISHED") keep.Add(src[i]);
            }
            return keep.Count == src.Length ? src : keep.ToArray();
        }

        private static void Arm(Guard g)
        {
            Fsm fsm = g.Fsm.Fsm;
            if (fsm == null) return;

            FsmState[] states = fsm.States;
            for (int i = 0; i < states.Length; i++)
            {
                FsmState s = states[i];
                FsmTransition[] orig = s.Transitions;
                FsmTransition[] filtered = KeepFinishedOnly(orig);
                if (!ReferenceEquals(filtered, orig))
                {
                    g.SavedStates[s] = orig;
                    s.Transitions = filtered;
                }
            }

            FsmTransition[] gOrig = fsm.GlobalTransitions;
            if (gOrig != null && gOrig.Length > 0)
            {
                g.SavedGlobal = gOrig;
                g.HasSavedGlobal = true;
                fsm.GlobalTransitions = new FsmTransition[0];
            }
        }

        private void DisarmAll()
        {
            for (int i = 0; i < guards.Count; i++)
            {
                Guard g = guards[i];
                if (g.Fsm == null) continue;
                foreach (KeyValuePair<FsmState, FsmTransition[]> kv in g.SavedStates) kv.Key.Transitions = kv.Value;
                if (g.HasSavedGlobal) g.Fsm.Fsm.GlobalTransitions = g.SavedGlobal;
            }
            guards.Clear();

            foreach (KeyValuePair<Joint, float[]> kv in joints)
            {
                if (kv.Key == null) continue;
                kv.Key.breakForce = kv.Value[0];
                kv.Key.breakTorque = kv.Value[1];
            }
            joints.Clear();

            for (int i = 0; i < heads.Count; i++)
            {
                if (heads[i].Fsm == null || float.IsNaN(heads[i].OrigHeadForce)) continue;
                FsmFloat hf = heads[i].Fsm.FsmVariables.FindFsmFloat("HeadForce");
                if (hf != null) hf.Value = heads[i].OrigHeadForce;
            }
            heads.Clear();

            if (!float.IsNaN(origGlobalHeadForce))
            {
                FsmFloat ghf = FsmVariables.GlobalVariables.FindFsmFloat("HeadForce");
                if (ghf != null) ghf.Value = origGlobalHeadForce;
                origGlobalHeadForce = float.NaN;
            }
            lastCount = -1;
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
                bool hit = f.FsmName.ToLowerInvariant().Contains("death") || PathOf(f.transform).StartsWith("PLAYER");
                if (!hit) continue;

                StringBuilder sb = new StringBuilder();
                FsmState[] states = f.FsmStates;
                for (int k = 0; k < states.Length && k < 12; k++) sb.Append(states[k].Name).Append(", ");
                ModConsole.Print("[GodMode] " + PathOf(f.transform) + " :: " + f.FsmName + " [" + f.ActiveStateName + "] states: " + sb);
                shown++;
            }
            ModConsole.Print("[GodMode] guarding " + guards.Count + ", listed " + shown + " FSM(s)");

            // докладний дамп перших FSM смерті: стани і переходи (щоб бачити, що саме блокується)
            int dumped = 0;
            for (int i = 0; i < all.Length && dumped < 6; i++)
            {
                PlayMakerFSM f = all[i] as PlayMakerFSM;
                if (f == null || !IsDeathFsm(f)) continue;
                dumped++;
                StringBuilder d = new StringBuilder();
                FsmState[] st = f.FsmStates;
                for (int k = 0; k < st.Length; k++)
                {
                    d.Append(st[k].Name).Append("{");
                    FsmTransition[] tr = st[k].Transitions;
                    for (int m = 0; tr != null && m < tr.Length; m++)
                        d.Append(tr[m].FsmEvent != null ? tr[m].FsmEvent.Name : "?").Append("->").Append(tr[m].ToState).Append(" ");
                    d.Append("} ");
                }
                ModConsole.Print("[GodMode] DUMP " + PathOf(f.transform) + " :: " + f.FsmName + " :: " + d);

                if (f.gameObject.name == "DriverHeadPivot")
                {
                    StringBuilder x = new StringBuilder();
                    Joint[] js = f.GetComponentsInChildren<Joint>(true);
                    for (int k = 0; k < js.Length; k++)
                        x.Append(js[k].GetType().Name).Append("(break ").Append(js[k].breakForce).Append("/").Append(js[k].breakTorque).Append(") ");
                    FsmFloat[] fl = f.FsmVariables.FloatVariables;
                    for (int k = 0; k < fl.Length; k++) x.Append(fl[k].Name).Append("=").Append(fl[k].Value).Append(" ");
                    ModConsole.Print("[GodMode] HEAD joints/vars: " + x);
                }
            }
        }
    }
}
