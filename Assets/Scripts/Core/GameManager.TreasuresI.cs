using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Tesoros del lote I: Sack Head, Spider Mod, Shadow (y el disparador de Shiny Rock).</summary>
public partial class GameManager
{
    internal const int KindShadowItem = 50;        // Shadow: el dueño de Shadow elige qué objeto destruye el que muere
    internal const int ChoiceSetSpiderMod = 18;    // Spider Mod: monstruo (no atacado) que se reemplaza
    internal const int ChoiceSetSacredHeart = 19;  // Sacred Heart: dejar el 1 o cambiarlo a 6

    // ---------------------------------------------------------------- Sacred Heart

    /// <summary>Sacred Heart: la tirada del dueño salió 1; puede cambiarla a 6 (o dejarla).</summary>
    internal void BeginSacredHeart(PlayerData player)
    {
        if (player == null || NetworkPrototypeHelper.IsRemoteClient) return;
        PickRollLink(player, x => x.rollValue == 1 && (x.owner ?? GetCurrentPlayer()) == player, l => BeginChoice(player, ChoiceSetSacredHeart, 0, idx =>
        {
            if (idx != 1 || l.state != ChainLinkState.Pending || l.rollValue != 1) return;
            l.rollValue = Mathf.Clamp(6, 1, Mathf.Max(1, l.sides));
            l.label = $"Tirada: {l.rollValue}";
            OnChainRollChanged?.Invoke(l.id, l.rollValue, false);
            FireRollValueChanged(l);
        }));
    }

    // ---------------------------------------------------------------- Sack Head

    /// <summary>Sack Head: mira la cima de un mazo (elegido en el tablero); puedes ponerla en el fondo de ese mazo.</summary>
    internal void BeginSackHead(PlayerData player)
    {
        if (player == null || NetworkPrototypeHelper.IsRemoteClient) return;
        BeginChoice(player, ChoiceSetDeck, 3, idx =>
        {
            if (idx < 0) return;
            var deck = DeckFromIndex(idx);
            var top = PeekTopCard(deck);
            if (top == null) return;
            BeginCardDecision(player, top, toBottom => { if (toBottom) MoveTopCardToBottom(deck); });
        });
    }

    // ---------------------------------------------------------------- Spider Mod

    /// <summary>Espacios con un monstruo que se puede reemplazar: no el que se está atacando.</summary>
    private List<int> SpiderModSlots()
    {
        var valid = KillableMonsterSlots();
        var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (isInCombat && combatSlot != null && all != null) valid.Remove(all.IndexOf(combatSlot));
        return valid;
    }

    internal bool HasSpiderModTarget() => SpiderModSlots().Count > 0;

    /// <summary>Spider Mod: puedes poner un monstruo que no esté siendo atacado en el descarte y reemplazarlo con la cima del mazo (clic derecho: no).</summary>
    internal void BeginSpiderMod(PlayerData owner)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var valid = SpiderModSlots();
        if (valid.Count == 0) return;
        int mask = 0;
        foreach (var v in valid) mask |= 1 << v;
        BeginChoice(owner, ChoiceSetSpiderMod, mask, si =>
        {
            if (si < 0 || !SpiderModSlots().Contains(si)) return;
            var mgr = MonsterSlotManager.Instance;
            var all = mgr != null ? mgr.GetAllSlots() : null;
            if (all == null || si >= all.Count || all[si] == null || !all[si].HasMonster()) return;
            ReplaceMonsterInSlot(mgr, all[si]);
        });
    }

    // ---------------------------------------------------------------- Shiny Rock

    /// <summary>"Cada vez que actives un objeto" (Shiny Rock): ↷ o $ de un objeto (no de la carta de personaje).</summary>
    private void FireItemActivatedTriggers(PlayerData owner, CardData item)
    {
        if (owner == null || item == null || item.cardType == CardType.Character || item.cardType == CardType.Room) return;
        FireTrigger(TriggerEvent.OnItemActivated, owner);
        // Cursed Psy Horf (cualquiera) / Gurdy Jr. (solo el jugador atacante: isAttackRoll marca que lo activó quien está en combate)
        FireMonsterGlobalTriggers(TriggerEvent.OnItemActivated, owner, new TriggerContext { isAttackRoll = isInCombat && combatPlayer == owner });
    }

    // ---------------------------------------------------------------- Shadow

    /// <summary>Otro jugador (vivo) con Shadow: elige el objeto que destruye quien muere y se queda su Loot y sus ¢.</summary>
    internal PlayerData ShadowOwnerFor(PlayerData dying)
    {
        if (dying == null) return null;
        foreach (var p in PlayersInTurnOrder())
        {
            if (p == null || p == dying || p.health <= 0) continue;
            if (p.passiveItems.Exists(c => c != null && !c.silenced && c.cardName == "Shadow") || p.activeItems.Exists(c => c != null && !c.silenced && c.cardName == "Shadow")) return p;
        }
        return null;
    }

    /// <summary>Shadow: la carta de Loot que iba a descartar el que muere vuela a la mano del dueño de Shadow.</summary>
    private IEnumerator ShadowTakeLootRoutine(PlayerData thief, PlayerData victim, CardData c)
    {
        if (thief == null || victim == null || c == null) yield break;
        OnPassiveItemTriggered?.Invoke(thief, ShadowCardOf(thief));
        yield return StartCoroutine(StealRandomLootRoutine(thief, victim, c));
    }

    private CardData ShadowCardOf(PlayerData p) =>
        p.passiveItems.Find(c => c != null && !c.silenced && c.cardName == "Shadow") ?? p.activeItems.Find(c => c != null && !c.silenced && c.cardName == "Shadow");

    /// <summary>Shadow: su dueño elige cuál de 'options' destruye el que muere (al azar si no responde).</summary>
    private IEnumerator ShadowPickItemRoutine(PlayerData shadow, PlayerData dying, List<CardData> options, System.Action<CardData> done)
    {
        var opts = new List<KeyValuePair<PlayerData, CardData>>();
        foreach (var c in options) opts.Add(new KeyValuePair<PlayerData, CardData>(dying, c));
        int picked = -1; bool answered = false;
        OnPassiveItemTriggered?.Invoke(shadow, ShadowCardOf(shadow));
        BeginItemPick(shadow, opts, i => { picked = i; answered = true; }, KindShadowItem);
        while (!answered && _cardDecision != null) yield return null;
        done(picked >= 0 && picked < options.Count ? options[picked] : options[Random.Range(0, options.Count)]);
    }
}
