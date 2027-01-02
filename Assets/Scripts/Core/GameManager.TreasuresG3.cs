using System.Collections.Generic;
using UnityEngine;

/// <summary>Tesoros del lote G3: Lemon Mishap, Library Card, Infamy, I Can't Believe It's Not Butter Bean, Mom's Knife.</summary>
public partial class GameManager
{
    // ---------------------------------------------------------------- Library Card

    /// <summary>Library Card: una jugada de Loot más este turno (se borra al empezar el siguiente turno).</summary>
    internal void GrantBonusLootPlay(PlayerData p)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        p.bonusLootPlays = Mathf.Clamp(p.bonusLootPlays + 1, 0, 7);
        OnPlayerLootStateChanged?.Invoke(p);
    }

    private void ClearBonusLootPlays()
    {
        if (players == null) return;
        foreach (var p in players)
            if (p != null && (p.bonusLootPlays != 0 || p.lemonMishapActive || p.jailShield)) { p.bonusLootPlays = 0; p.lemonMishapActive = false; p.jailShield = false; OnPlayerLootStateChanged?.Invoke(p); } // Library Card / Lemon Mishap: "este turno"
    }

    // ---------------------------------------------------------------- Lemon Mishap

    private readonly List<KeyValuePair<PlayerData, CardData>> _lemonMishaps = new List<KeyValuePair<PlayerData, CardData>>();
    private int _lemonTurnSerial = -1;

    internal void ActivateLemonMishap(PlayerData owner, CardData card)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        if (_lemonTurnSerial != _turnSerial) { _lemonMishaps.Clear(); _lemonTurnSerial = _turnSerial; }
        _lemonMishaps.Add(new KeyValuePair<PlayerData, CardData>(owner, card));
        owner.lemonMishapActive = true; // bufo (limón) en su tablero
        OnPlayerLootStateChanged?.Invoke(owner);
        Debug.Log($"[Lemon Mishap] Activo hasta el final del turno ({_lemonMishaps.Count})");
    }

    /// <summary>Se hizo una tirada: si es de ataque y salió 1 o 2, cada Lemon Mishap activo este turno causa 1 de daño a cada monstruo.</summary>
    private void FireLemonMishap(int value, bool attackRoll)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || !attackRoll || value < 1 || value > 2) return;
        if (_lemonTurnSerial != _turnSerial || _lemonMishaps.Count == 0) return;
        foreach (var kv in _lemonMishaps)
        {
            var link = new ChainLink
            {
                kind = ChainLinkKind.Trigger, owner = kv.Key, card = kv.Value,
                label = "Lemon Mishap: 1 de daño a cada monstruo"
            };
            link.resolve = () => { DamageAllMonsters(1); return true; };
            PushChainLink(link);
        }
    }

    // ---------------------------------------------------------------- Infamy

    /// <summary>Infamy: no recibes daño de combate con tiradas de ataque de 1.</summary>
    internal bool InfamyBlocks(PlayerData p, int attackRoll)
    {
        string by = attackRoll == 1 && CountItemsNamed(p, "Infamy") > 0 ? "Infamy"
                  : attackRoll == 4 && CountItemsNamed(p, "Placenta") > 0 ? "Placenta" : null; // Placenta: con un 4
        if (by == null && NoCombatDamageItemFor(p, attackRoll) is CardData dw) by = dw.cardName; // Dead Weight: con un 1
        if (by == null) return false;
        LogPrevention($"{LogName(p)} no recibe daño de combate con la tirada de {attackRoll} ({LogCardName(by)})");
        return true;
    }

    // ---------------------------------------------------------------- Mom's Knife

    /// <summary>Causaste daño de combate a 'hit' con una tirada de ataque de 6: cada Mom's Knife causa 1 de daño a cada OTRO monstruo.</summary>
    private void FireMomsKnife(PlayerData attacker, CardData hit, int attackRoll)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || attacker == null) return;
        int n = OtherMonstersSplashCount(attacker, attackRoll, out var knife); // Mom's Knife (con un 6) / Soy Milk (siempre)
        FireMomsKnife(attacker, hit, attackRoll, n, knife);
    }

    /// <summary>Igual, con la cuenta tomada ANTES del golpe: si el golpe mata al monstruo, los tesoros de recompensa
    /// (p.ej. un Soy Milk recién ganado) no estaban al causar el daño y no cuentan.</summary>
    private void FireMomsKnife(PlayerData attacker, CardData hit, int attackRoll, int n, CardData knife)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || attacker == null) return;
        if (n <= 0) return;
        for (int i = 0; i < n; i++)
        {
            var link = new ChainLink
            {
                kind = ChainLinkKind.Trigger, owner = attacker, card = knife,
                label = $"{(knife != null ? knife.cardName : "Mom's Knife")}: 1 de daño a cada otro monstruo"
            };
            link.resolve = () => { DamageOtherMonsters(hit, 1); return true; };
            PushChainLink(link);
        }
    }

    private void DamageOtherMonsters(CardData except, int amount)
    {
        if (amount <= 0 || NetworkPrototypeHelper.IsRemoteClient || MonsterSlotManager.Instance == null) return;
        var slots = new List<MonsterSlot>(MonsterSlotManager.Instance.GetAllSlots());
        foreach (var slot in slots)
        {
            if (slot == null || !slot.HasMonster()) continue;
            var m = slot.GetMonsterData();
            if (m == null || m == except || !IsMonsterLike(m)) continue; // también Gus (habitación atacable)
            MonsterSlotManager.Instance.DamageMonster(slot, amount);
        }
    }

    // ---------------------------------------------------------------- I Can't Believe It's Not Butter Bean

    /// <summary>¿Hay un eslabón cancelable de esos tipos que NO sea de 'owner'?</summary>
    internal bool HasCancellableLinkOfOthers(ChainLinkKind[] kinds, PlayerData owner)
    {
        foreach (var l in Chain.Links)
        {
            if (l.state != ChainLinkState.Pending || l.owner == owner) continue;
            if (l.card != null && l.card.cardType == CardType.Room) continue;
            if (!ChainLink.IsCancellable(l.kind, l.card)) continue;
            if (kinds == null || kinds.Length == 0 || System.Array.IndexOf(kinds, l.kind) >= 0) return true;
        }
        return false;
    }

    internal PlayerData ChainLinkOwner(int linkId)
    {
        var l = Chain.FindLink(linkId);
        return l != null ? l.owner : null;
    }
}
