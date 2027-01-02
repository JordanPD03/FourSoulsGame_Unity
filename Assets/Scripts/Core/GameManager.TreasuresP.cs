using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Tesoros del lote P: Libra, P.H.D., Mutant Spider, Mom's Eye Shadow, Magnet y Mama Haunt.</summary>
public partial class GameManager
{
    internal const int ChoiceSetPhd = 30;          // P.H.D.: +1 / -1 / no cambiar (extra: bit0 +1 posible, bit1 -1 posible, bits 4+: valor)
    internal const int ChoiceSetMutantSpider = 31; // Mutant Spider: uno de los 4 dados (extra: 5 bits por dado)
    internal const int ChoiceSetEyeShadow = 32;    // Mom's Eye Shadow: monstruo (bits 0-15) o el mazo de monstruos (bit 16)
    internal const int EyeShadowDeckOption = 16;

    private static CardData ItemNamedOf(PlayerData p, string name)
    {
        if (p == null) return null;
        foreach (var c in p.passiveItems) if (c != null && !c.silenced && c.cardName == name) return c;
        foreach (var c in p.activeItems) if (c != null && !c.silenced && c.cardName == name) return c;
        return null;
    }

    // ---------------------------------------------------------------- Mama Haunt

    /// <summary>Mama Haunt: el personaje de 'p' no se recarga en su paso de recarga.</summary>
    private bool BlocksCharacterRecharge(PlayerData p)
    {
        if (p == null) return false;
        foreach (var c in p.passiveItems) if (c != null && c.blocksCharacterRecharge) return true;
        foreach (var c in p.activeItems) if (c != null && c.blocksCharacterRecharge) return true;
        return false;
    }

    // ---------------------------------------------------------------- Magnet

    /// <summary>Magnet: cada vez que otro jugador gana ¢, le debe dar 1¢ al dueño de Magnet (entra en la cadena).</summary>
    private void FireMagnet(PlayerData gainer)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || gainer == null) return;
        foreach (var p in PlayersInTurnOrder())
        {
            if (p == null || p == gainer) continue;
            var item = ItemNamedOf(p, "Magnet");
            if (item == null) continue;
            var owner = p;
            var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = owner, card = item, label = $"Magnet: {gainer.playerName} le da 1¢ a {owner.playerName}" };
            link.resolve = () =>
            {
                if (gainer.coins <= 0) return true;
                // El pago de Magnet no cuenta como "ganar ¢" (evita cadenas de efectos sobre la misma moneda)
                _suppressCoinTriggers++; _logSuppressDeltas++;
                try { TransferCoins(gainer, owner, 1); }
                finally { _suppressCoinTriggers = Mathf.Max(0, _suppressCoinTriggers - 1); _logSuppressDeltas--; }
                LogGame($"{LogName(gainer)} le da <b>1¢</b> a {LogName(owner)} ({LogCardName("Magnet")})");
                return true;
            };
            PushChainLink(link);
        }
    }

    // ---------------------------------------------------------------- P.H.D.

    /// <summary>P.H.D.: su dueño puede sumar o restar 1 a cada una de sus tiradas que no sean de ataque (entra encima de la tirada).</summary>
    private void FirePhd(ChainLink roll, PlayerData roller, bool attackRoll)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || attackRoll || roll == null || roller == null) return;
        var item = ItemNamedOf(roller, "P.H.D.");
        if (item == null) return;
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = roller, card = item, label = "P.H.D.: puede sumar o restar 1 a su tirada" };
        link.resolve = () =>
        {
            if (roll.state != ChainLinkState.Pending) return true; // la tirada ya no está
            int v = roll.rollValue;
            int mask = (v < roll.sides ? 1 : 0) | (v > 1 ? 2 : 0) | (Mathf.Clamp(v, 1, 20) << 4);
            BeginChoice(roller, ChoiceSetPhd, mask, idx =>
            {
                if (roll.state != ChainLinkState.Pending) return;
                if (idx == 0 && roll.rollValue < roll.sides) { ApplyRollDelta(roll, 1); LogGame($"{LogName(roller)} suma 1 a su tirada ({LogCardName("P.H.D.")})"); }
                else if (idx == 1 && roll.rollValue > 1) { ApplyRollDelta(roll, -1); LogGame($"{LogName(roller)} resta 1 a su tirada ({LogCardName("P.H.D.")})"); }
            });
            return true;
        };
        PushChainLink(link);
    }

    // ---------------------------------------------------------------- Mutant Spider

    private readonly List<PlayerData> _mutantSpiderQueue = new List<PlayerData>();

    /// <summary>Servidor → clientes: animación de 4 dados a la vez (Mutant Spider).</summary>
    public event Action<int, int[]> OnMultiDiceRolled;

    /// <summary>Mutant Spider: queda como bufo en su dueño hasta la próxima tirada de cualquier jugador.</summary>
    internal void ActivateMutantSpider(PlayerData owner)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        _mutantSpiderQueue.Add(owner);
        owner.mutantSpiderPending++;
        OnPlayerLootStateChanged?.Invoke(owner); // bufo visible en su tablero
        LogGame($"{LogName(owner)}: la próxima tirada se hace con 4 dados ({LogCardName("Mutant Spider")})");
    }

    /// <summary>Si hay un Mutant Spider pendiente, esta tirada se hace con 4 dados y su dueño elige el resultado. true = la tirada sigue por aquí.</summary>
    private bool TryMutantSpiderRoll(int sides, int firstValue, Action<int> onResult, PlayerData roller, bool isAttackRoll, int category, CardData rollSource)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || _mutantSpiderQueue.Count == 0) return false;
        var owner = _mutantSpiderQueue[0];
        _mutantSpiderQueue.RemoveAt(0);
        if (owner == null) return false;
        owner.mutantSpiderPending = Mathf.Max(0, owner.mutantSpiderPending - 1);
        OnPlayerLootStateChanged?.Invoke(owner); // se quita el bufo
        var vals = new int[4];
        vals[0] = firstValue;
        for (int i = 1; i < 4; i++) vals[i] = UnityEngine.Random.Range(1, sides + 1);
        StartCoroutine(MutantSpiderRoutine(owner, sides, vals, onResult, roller, isAttackRoll, category, rollSource));
        return true;
    }

    private IEnumerator MutantSpiderRoutine(PlayerData owner, int sides, int[] vals, Action<int> onResult, PlayerData roller, bool isAttackRoll, int category, CardData rollSource)
    {
        _rollsInFlight++; // la cadena y el combate esperan a esta tirada
        PauseTurnTimer();
        OnMultiDiceRolled?.Invoke(sides, vals);
        bool animDone = diceRollerUI == null;
        if (diceRollerUI != null) diceRollerUI.RollMultiDice(sides, vals, () => animDone = true);
        while (!animDone) yield return null;

        int enc = 0;
        for (int i = 0; i < 4; i++) enc |= (Mathf.Clamp(vals[i], 1, 31) & 31) << (5 * i);
        int pick = -1;
        bool answered = false;
        BeginChoice(owner, ChoiceSetMutantSpider, enc, idx => { pick = idx; answered = true; });
        while (!answered) yield return null;
        int value = vals[pick >= 0 && pick < 4 ? pick : 0];
        LogGame($"{LogName(owner)} elige el {value} de los dados {vals[0]}, {vals[1]}, {vals[2]} y {vals[3]} ({LogCardName("Mutant Spider")})");
        ResumeTurnTimer();
        try { PushRollLink(sides, value, roller, onResult, isAttackRoll, rollSource, category); }
        finally { _rollsInFlight = Mathf.Max(0, _rollsInFlight - 1); }
    }

    internal void Network_MirrorMultiDice(int sides, int[] vals)
    {
        if (diceRollerUI != null && vals != null) diceRollerUI.RollMultiDice(sides, vals, null);
    }

    // ---------------------------------------------------------------- Mom's Eye Shadow

    private bool _combatRetargeted;

    /// <summary>Otro jugador declaró un ataque a un monstruo: cada Mom's Eye Shadow de los demás entra en la cadena.</summary>
    private void FireMomsEyeShadow(PlayerData attacker)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || attacker == null) return;
        foreach (var p in PlayersInTurnOrder())
        {
            if (p == null || p == attacker) continue;
            var item = ItemNamedOf(p, "Mom's Eye Shadow");
            if (item == null) continue;
            var owner = p;
            var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = owner, card = item, label = $"Mom's Eye Shadow: {owner.playerName} elige qué monstruo ataca {attacker.playerName}" };
            link.resolve = () => { BeginEyeShadowPick(owner, attacker); return true; };
            PushChainLink(link);
        }
    }

    private int EyeShadowMask(bool includeDeck)
    {
        int mask = 0;
        var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (all != null)
            for (int i = 0; i < all.Count && i < 16; i++)
            {
                var s = all[i];
                if (s == null || s.IsSpecialSlot || !s.HasMonster() || IsMonsterDying(s.GetMonsterData()) || SlotCannotBeAttacked(s, false)) continue;
                mask |= 1 << i;
            }
        if (includeDeck && GetDeck(DeckType.Monster).Count > 0) mask |= 1 << EyeShadowDeckOption;
        return mask;
    }

    private void BeginEyeShadowPick(PlayerData owner, PlayerData attacker)
    {
        if (owner == null || !isInCombat || combatPlayer != attacker || combatSlot == null) return; // el ataque ya terminó
        int mask = EyeShadowMask(true);
        if (mask == 0) return;
        BeginChoice(owner, ChoiceSetEyeShadow, mask, idx =>
        {
            if (idx < 0 || !isInCombat || combatPlayer != attacker) return; // "puedes": no cambió nada
            var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
            if (all == null) return;
            if (idx == EyeShadowDeckOption)
            {
                // El mazo: el dueño elige en qué espacio va la cima y el ataque pasa a esa carta
                int smask = 0;
                for (int i = 0; i < all.Count && i < 16; i++) if (all[i] != null && !all[i].IsSpecialSlot) smask |= 1 << i;
                if (smask == 0 || GetDeck(DeckType.Monster).Count == 0) return;
                BeginChoice(owner, ChoiceSetD10, smask, si =>
                {
                    if (!isInCombat || combatPlayer != attacker) return;
                    if (si < 0) si = all.IndexOf(combatSlot); // sin elegir: encima del monstruo atacado
                    if (si < 0 || si >= all.Count || all[si] == null || all[si].IsSpecialSlot) return;
                    var slot = all[si];
                    var card = DrawRawMonster();
                    if (card == null) return;
                    MonsterSlotManager.Instance.PlaceOverlayMonster(slot, card);
                    LogGame($"{LogName(owner)} hace que {LogName(attacker)} ataque la cima del mazo: {LogCard(card)} ({LogCardName("Mom's Eye Shadow")})");
                    if (card.monsterKind != MonsterKind.Normal)
                    {
                        // Evento / maldición: hace su efecto y el ataque termina (ya se gastó)
                        EndCombat(monsterDefeated: false, playerDefeated: false);
                        ResolvePlacedSpecial(slot, card, attacker, true, false);
                        return;
                    }
                    RetargetCombat(slot);
                });
                return;
            }
            if (idx >= all.Count || all[idx] == null || (EyeShadowMask(false) & (1 << idx)) == 0) return;
            if (all[idx] == combatSlot) return; // eligió el mismo monstruo
            LogGame($"{LogName(owner)} hace que {LogName(attacker)} ataque a {LogCard(all[idx].GetMonsterData())} ({LogCardName("Mom's Eye Shadow")})");
            RetargetCombat(all[idx]);
        });
    }

    /// <summary>El ataque en curso pasa a ser contra el monstruo de 'slot' (el combate no termina: sigue con el nuevo objetivo).</summary>
    private void RetargetCombat(MonsterSlot slot)
    {
        if (!isInCombat || slot == null || !slot.HasMonster()) return;
        var p = combatPlayer;
        var old = combatSlot;
        _combatRetargeted = true; // CombatRoutine: el cambio de monstruo no es una muerte
        OnCombatEnded?.Invoke(p, old); // quita la marca de combate del anterior (y en los clientes)
        combatSlot = slot;
        OnCombatStarted?.Invoke(p, slot);
    }
}
