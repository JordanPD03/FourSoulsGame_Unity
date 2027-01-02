using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Personajes del lote R: Bethany (Book of Virtues), The Baleful (Soulbond), Jacob & Esau (Sibling Rivalry), Flash Isaac (Classic Roller) y las variantes de Eden.</summary>
public partial class GameManager
{
    internal const int ChoiceSetClassicRoller = 40; // Classic Roller: uno de los 2 dados (extra: 5 bits por dado)
    internal const int ChoiceSetVirtues = 41;       // Book of Virtues: monstruo o jugador (tablero)
    internal const int KindSoulbondPlayer = 88;     // Soulbond: otro jugador que muere (tablero)
    internal const int KindSiblingPlayer = 89;      // Sibling Rivalry: jugador no activo que se une al próximo ataque (tablero)
    internal const int KindClassicPlayer = 90;      // Classic Roller: otro jugador que elige el resultado (tablero)
    internal const int KindVirtuesPlayer = 91;      // Book of Virtues: otro jugador que lootea 1 contigo (tablero)

    // ---------------------------------------------------------------- Eden: variantes de la carta

    private int _characterVariant; // variante del frente de Eden en esta partida (0 = la normal)

    /// <summary>Servidor: elige al azar el frente de Eden para esta partida (todos ven el mismo).</summary>
    internal int RollCharacterVariant()
    {
        var so = CharacterSelectionUI.Instance != null ? CharacterSelectionUI.Instance.ResolveCharacterSO(CharacterType.Eden) : null;
        int n = so != null ? so.VariantCount : 1;
        SetCharacterVariant(Random.Range(0, Mathf.Max(1, n)));
        return _characterVariant;
    }

    internal void SetCharacterVariant(int v) { _characterVariant = Mathf.Max(0, v); ApplyCharacterVariant(); }

    private void ApplyCharacterVariant()
    {
        var cs = CharacterSelectionUI.Instance != null ? CharacterSelectionUI.Instance : FindFirstObjectByType<CharacterSelectionUI>(FindObjectsInactive.Include);
        var so = cs != null ? cs.ResolveCharacterSO(CharacterType.Eden) : null;
        if (so != null) so.SetVariant(_characterVariant);
    }

    // ---------------------------------------------------------------- The Baleful

    /// <summary>The Baleful: +1 de ataque con 1 o 2 almas; +2 con 3 o más.</summary>
    internal static int BalefulAttackBonus(PlayerData p) =>
        p == null || p.character != CharacterType.TheBaleful ? 0 : p.souls >= 3 ? 2 : p.souls >= 1 ? 1 : 0;

    // ---------------------------------------------------------------- Soulbond

    private static bool HasItemFlag(PlayerData p, System.Func<CardData, bool> f)
    {
        if (p == null) return false;
        foreach (var c in p.passiveItems) if (c != null && f(c)) return true;
        foreach (var c in p.activeItems) if (c != null && f(c)) return true;
        return false;
    }

    /// <summary>Soulbond: no pierde ¢ ni descarta Loot al pagar la pena de muerte.</summary>
    internal bool SoulbondSpares(PlayerData p) => HasItemFlag(p, c => c.noDeathLootCoinPenalty);

    /// <summary>Soulbond: murió su dueño → elige a otro jugador; ese jugador muere.</summary>
    internal void BeginSoulbondKill(PlayerData owner)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var opts = new List<PlayerData>();
        foreach (var p in PlayersInTurnOrder()) if (p != null && p != owner && p.health > 0 && !IsRoundOneDead(p)) opts.Add(p);
        if (opts.Count == 0) return;
        BeginPlayerPick(owner, opts, i =>
        {
            var t = i >= 0 && i < opts.Count ? opts[i] : opts[0]; // obligatorio
            if (t == null || t.health <= 0) return;
            LogGame($"{LogName(owner)} elige a {LogName(t)}: muere ({LogCardName("Soulbond")})");
            KillPlayer(t);
        }, KindSoulbondPlayer);
    }

    // ---------------------------------------------------------------- Book of Virtues

    /// <summary>Book of Virtues: cada vez que su dueño mata a un monstruo, elige a otro jugador; los dos lootean 1.</summary>
    private void FireBookOfVirtuesKill(PlayerData killer)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || killer == null) return;
        var books = killer.activeItems.FindAll(c => c != null && c.killLootWithOther);
        books.AddRange(killer.passiveItems.FindAll(c => c != null && c.killLootWithOther));
        foreach (var it in books)
        {
            var item = it;
            var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = killer, card = item, label = $"{item.cardName}: elige a otro jugador, los dos lootean 1" };
            link.resolve = () =>
            {
                var opts = new List<PlayerData>();
                foreach (var p in PlayersInTurnOrder()) if (p != null && p != killer && !IsRoundOneDead(p)) opts.Add(p);
                if (opts.Count == 0) { GiveLootCards(killer, 1); return true; }
                BeginPlayerPick(killer, opts, i =>
                {
                    var o = i >= 0 && i < opts.Count ? opts[i] : opts[0];
                    LogGame($"{LogName(killer)} y {LogName(o)} lootean 1 ({LogCard(item)})");
                    GiveLootCards(killer, 1);
                    if (o != null) GiveLootCards(o, 1);
                }, KindVirtuesPlayer);
                return true;
            };
            PushChainLink(link);
        }
    }

    // ---------------------------------------------------------------- Sibling Rivalry

    private bool _siblingCombat; // el combate en curso tiene unidos por Sibling Rivalry (como los de Gus, pero contra cualquier monstruo)

    /// <summary>Sibling Rivalry: elige a un jugador no activo; se une al próximo ataque que declare el jugador activo este turno.</summary>
    internal void BeginSiblingRivalry(PlayerData owner)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var active = GetCurrentPlayer();
        var opts = new List<PlayerData>();
        foreach (var p in PlayersInTurnOrder()) if (p != null && p != active && p.health > 0 && !IsRoundOneDead(p)) opts.Add(p);
        if (opts.Count == 0) return;
        BeginPlayerPick(owner, opts, i =>
        {
            var t = i >= 0 && i < opts.Count ? opts[i] : null;
            if (t == null || t == GetCurrentPlayer()) return;
            t.siblingMarked = true;
            OnPlayerLootStateChanged?.Invoke(t); // debufo visible en su tablero
            LogGame($"{LogName(t)} se unirá al próximo ataque de {LogName(GetCurrentPlayer())} ({LogCardName("Sibling Rivalry")})");
        }, KindSiblingPlayer);
    }

    /// <summary>BeginCombat: los marcados por Sibling Rivalry se unen a este ataque (tiran después de cada tirada de ataque del activo).</summary>
    private void ApplySiblingRivalryOnDeclare(PlayerData active, MonsterSlot slot)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || players == null || slot == null || slot.IsSpecialSlot) return;
        bool any = false;
        foreach (var p in PlayersInTurnOrder())
        {
            if (p == null || !p.siblingMarked) continue;
            p.siblingMarked = false;
            OnPlayerLootStateChanged?.Invoke(p);
            if (p == active || p.health <= 0) continue;
            if (!_gusHelpers.Contains(p)) _gusHelpers.Add(p);
            p.siblingAttacking = true; // el debufo sigue mientras dure este ataque
            OnPlayerLootStateChanged?.Invoke(p);
            any = true;
        }
        if (any) _siblingCombat = true;
    }

    /// <summary>Fin del turno: las marcas sin usar se pierden ("en este turno") y se quita el debufo de ataque.</summary>
    private void ClearSiblingMarks()
    {
        if (players == null) return;
        foreach (var p in players)
            if (p != null && (p.siblingMarked || p.siblingAttacking))
            {
                p.siblingMarked = false; p.siblingAttacking = false;
                if (!NetworkPrototypeHelper.IsRemoteClient) OnPlayerLootStateChanged?.Invoke(p);
            }
    }

    /// <summary>El ataque terminó o se canceló: los unidos por Sibling Rivalry dejan de mostrar el debufo.</summary>
    private void ClearSiblingAttacking()
    {
        if (players == null) return;
        foreach (var p in players)
            if (p != null && p.siblingAttacking) { p.siblingAttacking = false; if (!NetworkPrototypeHelper.IsRemoteClient) OnPlayerLootStateChanged?.Invoke(p); }
    }

    /// <summary>Un unido de Sibling Rivalry dio el golpe final: también gana las recompensas del monstruo.</summary>
    private void GrantSiblingRewards(PlayerData h, CardData m, MonsterSlot slot)
    {
        if (h == null || m == null || NetworkPrototypeHelper.IsRemoteClient) return;
        LogGame($"{LogName(h)} dio el golpe final: también gana las recompensas de {LogCard(m)} ({LogCardName("Sibling Rivalry")})");
        if (m.rewardCoins > 0) ChangePlayerCoinsFromMonster(h, m.rewardCoins, slot);
        if (m.rewardLootCards > 0) GiveLootCards(h, m.rewardLootCards);
        if (m.rewardTreasure > 0) GrantTreasuresStaggered(h, m.rewardTreasure);
    }

    // ---------------------------------------------------------------- Classic Roller

    /// <summary>Classic Roller: elige una tirada de la cadena; su dueño la vuelve a tirar con 2 dados, elige a otro jugador y ese jugador elige el resultado.</summary>
    internal void BeginClassicRoller(PlayerData owner, CardData source)
    {
        if (NetworkPrototypeHelper.IsRemoteClient) return;
        PickRollLink(owner, null, l => StartCoroutine(ClassicRollerRoutine(l))); // con varias tiradas, se elige cuál (la cadena espera la elección)
    }

    private IEnumerator ClassicRollerRoutine(ChainLink l)
    {
        _rollsInFlight++; // la cadena espera a los 2 dados y a las dos elecciones
        PauseTurnTimer();
        try
        {
            if (l == null || l.state != ChainLinkState.Pending) yield break;
            int sides = Mathf.Max(1, l.sides);
            var vals = new int[2];
            for (int i = 0; i < 2; i++) vals[i] = Random.Range(1, sides + 1);
            OnMultiDiceRolled?.Invoke(sides, vals);
            bool animDone = diceRollerUI == null;
            if (diceRollerUI != null) diceRollerUI.RollMultiDice(sides, vals, () => animDone = true);
            while (!animDone) yield return null;

            // Su controlador elige a otro jugador
            var controller = l.owner ?? GetCurrentPlayer();
            var opts = new List<PlayerData>();
            foreach (var p in PlayersInTurnOrder()) if (p != null && p != controller && !IsRoundOneDead(p)) opts.Add(p);
            PlayerData chooser = controller;
            if (opts.Count > 0)
            {
                bool picked = false; int pi = -1;
                BeginPlayerPick(controller, opts, i => { pi = i; picked = true; }, KindClassicPlayer);
                while (!picked) yield return null;
                chooser = pi >= 0 && pi < opts.Count ? opts[pi] : opts[0];
            }

            // Ese jugador elige uno de los 2 dados
            int enc = (Mathf.Clamp(vals[0], 1, 31) & 31) | ((Mathf.Clamp(vals[1], 1, 31) & 31) << 5);
            bool answered = false; int pick = -1;
            BeginChoice(chooser, ChoiceSetClassicRoller, enc, idx => { pick = idx; answered = true; });
            while (!answered) yield return null;
            int raw = vals[pick == 1 ? 1 : 0];
            LogGame($"{LogName(chooser)} elige el {raw} de los dados {vals[0]} y {vals[1]} ({LogCardName("Classic Roller")})");
            if (l.state != ChainLinkState.Pending) yield break;
            l.rollValue = Mathf.Clamp(raw + l.rollPreBuff, 1, sides);
            l.label = l.rollPreBuff != 0 ? $"Tirada: {l.rollValue} ({raw}{(l.rollPreBuff > 0 ? "+" : "")}{l.rollPreBuff} de bufos)" : $"Tirada: {l.rollValue}";
            OnChainRollChanged?.Invoke(l.id, l.rollValue, false); // sin volver a animar el dado: los 2 dados ya se tiraron
            FireRollValueChanged(l);
            Chain.RequestWindowReopen(); // se puede responder al nuevo resultado
        }
        finally
        {
            ResumeTurnTimer();
            _rollsInFlight = Mathf.Max(0, _rollsInFlight - 1);
        }
    }
}
