#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Pruebas de la lógica pura de ChainManager (sin escena). Menú: Four Souls > Probar cadena de efectos.
/// También sirve desde la terminal con Unity cerrado:
/// Unity.exe -batchmode -quit -projectPath . -executeMethod ChainManagerSelfTest.RunBatch -logFile -
/// </summary>
public static class ChainManagerSelfTest
{
    private static int _failed;
    private static int _passed;

    [MenuItem("Four Souls/Probar cadena de efectos")]
    public static void RunFromMenu()
    {
        Run();
        EditorUtility.DisplayDialog("Cadena de efectos", _failed == 0 ? $"OK: {_passed} comprobaciones" : $"FALLÓ: {_failed} (ver Console)", "OK");
    }

    public static void RunBatch()
    {
        Run();
        EditorApplication.Exit(_failed == 0 ? 0 : 1);
    }

    private static void Run()
    {
        _failed = 0; _passed = 0;
        TestLifoOrder();
        TestCancel();
        TestCancelRejectsLinkAbove();
        TestFizzle();
        TestWindowClosesWhenAllPass();
        TestWindowTimesOut();
        TestAddRestartsWindow();
        TestRollLinkLookup();
        TestReopenWindowAfterModify();
        TestResolutionHold();
        Debug.Log($"[ChainManagerSelfTest] Terminado: {_passed} OK, {_failed} fallos.");
    }

    // --- utilidades ---
    private static void Check(bool cond, string what)
    {
        if (cond) { _passed++; return; }
        _failed++;
        Debug.LogError($"[ChainManagerSelfTest] FALLÓ: {what}");
    }

    private class Clock { public float t; }

    private static ChainManager NewChain(Clock clock, Func<List<PlayerData>> responders = null)
    {
        var c = new ChainManager { Now = () => clock.t };
        if (responders != null) c.GetResponders = responders;
        return c;
    }

    /// <summary>Avanza la corrutina; cada "yield" equivale a un paso de 0.1 s del reloj falso.</summary>
    private static void Drain(IEnumerator it, Clock clock, Action beforeStep = null, int max = 5000)
    {
        int n = 0;
        while (true)
        {
            beforeStep?.Invoke();
            if (!it.MoveNext()) return;
            clock.t += 0.1f;
            if (++n > max) { Check(false, "la corrutina no terminó (¿bucle infinito?)"); return; }
        }
    }

    private static ChainLink Link(ChainLinkKind kind, PlayerData owner, string label, Func<bool> resolve)
    {
        return new ChainLink { kind = kind, owner = owner, label = label, resolve = resolve };
    }

    // --- casos ---
    private static void TestLifoOrder()
    {
        var clock = new Clock(); var chain = NewChain(clock);
        var p = new PlayerData(0, "A"); var order = new List<string>();
        chain.Add(Link(ChainLinkKind.Roll, p, "1", () => { order.Add("1"); return true; }));
        chain.Add(Link(ChainLinkKind.ItemAbility, p, "2", () => { order.Add("2"); return true; }));
        chain.Add(Link(ChainLinkKind.Loot, p, "3", () => { order.Add("3"); return true; }));
        Drain(chain.Run(), clock);
        Check(string.Join(",", order) == "3,2,1", $"LIFO: se esperaba 3,2,1 y fue {string.Join(",", order)}");
        Check(chain.Links.Count == 0 && !chain.IsRunning, "la cadena debe quedar vacía y detenida");
    }

    private static void TestCancel()
    {
        var clock = new Clock(); var chain = NewChain(clock);
        var p = new PlayerData(0, "A"); var order = new List<string>();
        var roll = chain.Add(Link(ChainLinkKind.Roll, p, "roll", () => { order.Add("roll"); return true; }));
        var d6 = chain.Add(Link(ChainLinkKind.ItemAbility, p, "d6", () => { order.Add("d6"); return true; }));
        ChainLink cancel = null;
        cancel = chain.Add(Link(ChainLinkKind.Loot, p, "cancel", () =>
        {
            order.Add("cancel");
            Check(chain.Cancel(d6.id, cancel, new[] { ChainLinkKind.ItemAbility }), "cancelar el D6 debe funcionar");
            return true;
        }));
        var states = new List<string>();
        chain.OnLinkResolved += (l, s) => states.Add($"{l.label}:{s}");
        Drain(chain.Run(), clock);
        Check(string.Join(",", order) == "cancel,roll", $"el D6 cancelado no debe ejecutarse: {string.Join(",", order)}");
        Check(string.Join(",", states) == "cancel:Resolved,d6:Cancelled,roll:Resolved", $"estados: {string.Join(",", states)}");
    }

    private static void TestCancelRejectsLinkAbove()
    {
        var clock = new Clock(); var chain = NewChain(clock);
        var p = new PlayerData(0, "A");
        var low = chain.Add(Link(ChainLinkKind.Loot, p, "low", null));
        var high = chain.Add(Link(ChainLinkKind.ItemAbility, p, "high", null));
        Check(!chain.Cancel(high.id, low, null), "un eslabón no puede cancelar a otro que está ENCIMA (ya habría resuelto)");
        Check(!chain.Cancel(low.id, low, null), "un eslabón no puede cancelarse a sí mismo");
        Check(!chain.Cancel(low.id, high, new[] { ChainLinkKind.ItemAbility }), "tipo no permitido (Loot) no debe cancelarse");
        Check(chain.Cancel(low.id, high, new[] { ChainLinkKind.Loot }), "cancelar uno de abajo con el tipo permitido sí");
    }

    private static void TestFizzle()
    {
        var clock = new Clock(); var chain = NewChain(clock);
        var p = new PlayerData(0, "A"); ChainLinkState? result = null;
        chain.Add(Link(ChainLinkKind.Loot, p, "bomba", () => false));
        chain.OnLinkResolved += (l, s) => result = s;
        Drain(chain.Run(), clock);
        Check(result == ChainLinkState.Fizzled, "resolve=false debe quedar Fizzled");
    }

    private static void TestWindowClosesWhenAllPass()
    {
        var clock = new Clock(); var p1 = new PlayerData(1, "B");
        var chain = NewChain(clock, () => new List<PlayerData> { p1 });
        bool resolved = false;
        chain.Add(Link(ChainLinkKind.Loot, p1, "x", () => { resolved = true; return true; }));
        int steps = 0;
        Drain(chain.Run(), clock, () => { if (++steps == 5) chain.Pass(p1); });
        Check(resolved, "debe resolver tras pasar el único elegible");
        Check(clock.t < ChainManager.WindowSeconds, $"debe cerrar ANTES de {ChainManager.WindowSeconds}s si todos pasan (t={clock.t:0.0})");
    }

    private static void TestWindowTimesOut()
    {
        var clock = new Clock(); var p1 = new PlayerData(1, "B");
        var chain = NewChain(clock, () => new List<PlayerData> { p1 });
        bool resolved = false;
        chain.Add(Link(ChainLinkKind.Loot, p1, "x", () => { resolved = true; return true; }));
        Drain(chain.Run(), clock);
        Check(resolved, "debe resolver al agotarse la ventana");
        Check(clock.t >= ChainManager.WindowSeconds - 0.01f, $"la ventana debe durar ~{ChainManager.WindowSeconds}s sin pases (t={clock.t:0.0})");
    }

    private static void TestAddRestartsWindow()
    {
        var clock = new Clock(); var p1 = new PlayerData(1, "B");
        var chain = NewChain(clock, () => new List<PlayerData> { p1 });
        chain.Add(Link(ChainLinkKind.Loot, p1, "a", () => true));
        int steps = 0;
        Drain(chain.Run(), clock, () =>
        {
            if (++steps == 30) chain.Add(Link(ChainLinkKind.Loot, p1, "b", () => true)); // a los ~3 s
        });
        Check(clock.t >= 3f + ChainManager.WindowSeconds - 0.3f, $"agregar un eslabón debe reiniciar la ventana (t={clock.t:0.0})");
    }

    private static void TestReopenWindowAfterModify()
    {
        var clock = new Clock(); var p1 = new PlayerData(1, "B");
        bool allowResponders = true;
        var chain = NewChain(clock, () => allowResponders ? new List<PlayerData> { p1 } : new List<PlayerData>());
        int windowsOpened = 0; var order = new List<string>();
        chain.OnWindowOpened += _ => windowsOpened++;
        chain.Add(Link(ChainLinkKind.Roll, p1, "roll", () => { order.Add("roll"); return true; }));
        chain.Add(Link(ChainLinkKind.ItemAbility, p1, "d6", () => { order.Add("d6"); chain.RequestWindowReopen(); return true; }));
        // La ventana inicial y la reabierta se cierran porque p1 pasa
        Drain(chain.Run(), clock, () => { if (chain.IsWindowOpen) chain.Pass(p1); });
        Check(windowsOpened == 2, $"debe abrirse una 2ª ventana tras modificar la tirada (aperturas={windowsOpened})");
        Check(string.Join(",", order) == "d6,roll", $"orden: {string.Join(",", order)}");
    }

    private static void TestResolutionHold()
    {
        var clock = new Clock(); var p1 = new PlayerData(1, "B");
        var chain = NewChain(clock);
        bool hold = false; var order = new List<string>();
        chain.ResolutionHold = () => hold;
        chain.Add(Link(ChainLinkKind.Roll, p1, "base", () => { order.Add("base"); return true; }));
        chain.Add(Link(ChainLinkKind.ItemAbility, p1, "sleight", () => { order.Add("sleight"); hold = true; return true; }));
        int steps = 0;
        Drain(chain.Run(), clock, () => { steps++; if (steps == 300) hold = false; }); // el jugador "termina" tras 300 pasos
        Check(string.Join(",", order) == "sleight,base", $"orden con espera: {string.Join(",", order)}");
        Check(steps >= 300, $"la cadena debe esperar mientras ResolutionHold sea true (pasos={steps})");
    }

    private static void TestRollLinkLookup()
    {
        var clock = new Clock(); var chain = NewChain(clock);
        var p = new PlayerData(0, "A");
        var roll = chain.Add(Link(ChainLinkKind.Roll, p, "roll", null));
        var d6 = chain.Add(Link(ChainLinkKind.ItemAbility, p, "d6", null));
        Check(chain.FindRollLinkBelow(d6) == roll, "el D6 debe encontrar la tirada que tiene debajo");
        Check(chain.FindRollLinkBelow(roll) == null, "la tirada no tiene otra tirada debajo");
    }
}
#endif
