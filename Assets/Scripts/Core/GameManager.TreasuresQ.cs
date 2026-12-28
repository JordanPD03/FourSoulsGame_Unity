using System.Collections.Generic;
using UnityEngine;

/// <summary>Tesoros del lote Q: Telepathy for Dummies, Smart Fly, Rubber Cement, Red Candle, Polyphemus, Rainbow Baby y The Wiz.</summary>
public partial class GameManager
{
    internal const int ChoiceSetRubberCement = 34;  // Rubber Cement: monstruo o jugador (tablero)
    internal const int ChoiceSetRedCandleHit = 35;  // Red Candle: monstruo o jugador (tablero)
    internal const int ChoiceSetWiz = 36;           // The Wiz: otro monstruo o jugador (tablero)
    internal const int ChoiceSetRedCandleNumber = 38; // Red Candle: el número
    internal const int KindSmartFly = 86;           // Smart Fly: cima mirada → ¿al descarte?
    internal const int KindTelepathy = 87;          // Telepathy for Dummies: ¿cambiar la tirada?

    /// <summary>Fin de los bufos "este turno" de Telepathy for Dummies y Red Candle (al empezar el turno siguiente).</summary>
    private void ClearTurnRollBuffs()
    {
        _redCandles.Clear();
        _redCandleAfterHit.Clear();
        _telepathy.Clear();
        if (players == null) return;
        foreach (var p in players)
        {
            if (p == null || (p.telepathyNumber == 0 && p.redCandleNumber == 0)) continue;
            p.telepathyNumber = 0; p.redCandleNumber = 0;
            OnPlayerLootStateChanged?.Invoke(p);
        }
    }

    // ---------------------------------------------------------------- Telepathy for Dummies

    private class TelepathyBuff { public PlayerData player; public CardData card; public int number; public int afterSerial; }
    private readonly List<TelepathyBuff> _telepathy = new List<TelepathyBuff>();

    /// <summary>Al inicio de su turno: tira; el resultado queda como bufo para su próxima tirada de este turno.</summary>
    internal void TelepathyRoll(PlayerData owner, CardData card)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        RollDice(6, v =>
        {
            _telepathy.RemoveAll(t => t.player == owner);
            _telepathy.Add(new TelepathyBuff { player = owner, card = card, number = v, afterSerial = _rollSerial }); // esta misma tirada no cuenta
            owner.telepathyNumber = v;
            OnPlayerLootStateChanged?.Invoke(owner);
            LogGame($"{LogName(owner)} saca {v}: puede cambiar su próxima tirada a {v} ({LogCardName("Telepathy for Dummies")})");
        }, owner);
    }

    /// <summary>Al hacer una tirada: si es la primera de 'roller' tras su Telepathy for Dummies, entra en la cadena encima de ella.</summary>
    private void CheckTelepathy(ChainLink roll, PlayerData roller, int rollSerial)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || roll == null || roller == null) return;
        var t = _telepathy.Find(x => x.player == roller && rollSerial > x.afterSerial);
        if (t == null) return;
        _telepathy.Remove(t); // es solo para la próxima tirada
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = roller, card = t.card, label = $"Telepathy for Dummies: puede cambiar la tirada a {t.number}" };
        link.resolve = () =>
        {
            if (roll.state != ChainLinkState.Pending) { ClearTelepathyBadge(roller); return true; }
            BeginCardDecision(roller, t.card, yes =>
            {
                if (yes && roll.state == ChainLinkState.Pending)
                {
                    roll.rollValue = Mathf.Clamp(t.number, 1, roll.sides);
                    roll.label = $"Tirada: {roll.rollValue}";
                    OnChainRollChanged?.Invoke(roll.id, roll.rollValue, false);
                    FireRollValueChanged(roll);
                    LogGame($"{LogName(roller)} cambia su tirada a {roll.rollValue} ({LogCardName("Telepathy for Dummies")})");
                }
                ClearTelepathyBadge(roller); // se pierde el bufo en cualquier caso
            }, KindTelepathy);
            return true;
        };
        PushChainLink(link);
    }

    private void ClearTelepathyBadge(PlayerData p)
    {
        if (p == null || p.telepathyNumber == 0) return;
        p.telepathyNumber = 0;
        OnPlayerLootStateChanged?.Invoke(p);
    }

    // ---------------------------------------------------------------- Smart Fly

    internal bool SmartFlyExhausted(PlayerData owner)
    {
        var item = ItemNamedOf(owner, "Smart Fly");
        return item != null && !item.isReady;
    }

    internal void SmartFlyRecharge(PlayerData owner)
    {
        var item = ItemNamedOf(owner, "Smart Fly");
        if (item != null && !item.isReady) RechargeItemCard(owner, item);
    }

    /// <summary>Smart Fly: mira la cima de un mazo (solo él); la pone en el descarte o la deja en la cima.</summary>
    internal void BeginSmartFly(PlayerData p)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        BeginChoice(p, ChoiceSetDeck, 4, idx =>
        {
            if (idx < 0) return;
            var deck = DeckFromIndex(idx);
            var top = PeekTopCard(deck);
            if (top == null) return;
            BeginCardDecision(p, top, toDiscard =>
            {
                if (!toDiscard) return;
                var list = GetDeck(deck);
                int ti = deck == DeckType.Treasure ? list.Count - 1 : 0;
                if (list.Count == 0 || list[ti] != top) return; // la cima cambió mientras decidía
                list.RemoveAt(ti);
                GetDiscardPile(top.cardType).Add(top);
                OnPileMoved?.Invoke(0, (int)top.cardType, top.cardId);
                StartCoroutine(Busy(PileMoveVisualRoutine(0, top)));
                LogGame($"{LogName(p)} pone la cima del mazo en el descarte ({LogCardName("Smart Fly")})");
            }, KindSmartFly);
        });
    }

    // ---------------------------------------------------------------- Red Candle

    private class RedCandleBuff { public PlayerData player; public CardData card; public int number; public int afterSerial; }
    private readonly List<RedCandleBuff> _redCandles = new List<RedCandleBuff>();

    /// <summary>Red Candle: elige un número; hasta el final del turno, cada tirada (posterior) con ese número causa 1 de daño a un monstruo o jugador.</summary>
    internal void BeginRedCandle(PlayerData owner, CardData card)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        BeginChoice(owner, ChoiceSetRedCandleNumber, 6, idx =>
        {
            int n = idx >= 0 && idx < 6 ? idx + 1 : Random.Range(1, 7);
            // Las tiradas ya hechas (aunque sigan en la cadena) no cuentan: solo las siguientes
            _redCandles.Add(new RedCandleBuff { player = owner, card = card, number = n, afterSerial = _rollSerial });
            owner.redCandleNumber = n;
            OnPlayerLootStateChanged?.Invoke(owner);
            LogGame($"{LogName(owner)} elige el {n}: hasta el final del turno, cada {n} causa 1 de daño ({LogCardName("Red Candle")})");
        });
    }

    private readonly List<KeyValuePair<int, int>> _redCandleAfterHit = new List<KeyValuePair<int, int>>(); // (serial, valor) de tiradas de ataque a monstruos

    /// <summary>Tiradas de ataque a un monstruo: Red Candle espera a que se aplique el golpe (del jugador o del monstruo). Devuelve si entró algo en la cadena.</summary>
    private bool FlushRedCandleAfterHit()
    {
        if (_redCandleAfterHit.Count == 0) return false;
        var list = new List<KeyValuePair<int, int>>(_redCandleAfterHit);
        _redCandleAfterHit.Clear();
        bool any = false;
        foreach (var kv in list) any |= CheckRedCandle(kv.Key, kv.Value, false);
        return any;
    }

    /// <summary>Al resolverse una tirada: cada Red Candle con ese número (elegido antes de tirarla) entra en la cadena.</summary>
    private bool CheckRedCandle(int rollSerial, int value, bool afterCombatHit)
    {
        if (NetworkPrototypeHelper.IsRemoteClient) return false;
        if (afterCombatHit)
        {
            if (_redCandles.Exists(rc => rc.player != null && rollSerial > rc.afterSerial && value == rc.number))
                _redCandleAfterHit.Add(new KeyValuePair<int, int>(rollSerial, value));
            return false;
        }
        bool pushed = false;
        foreach (var rc in new List<RedCandleBuff>(_redCandles))
        {
            if (rc.player == null || rollSerial <= rc.afterSerial || value != rc.number) continue;
            var who = rc.player;
            var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = who, card = rc.card, label = $"Red Candle: salió un {value}, causa 1 de daño" };
            link.resolve = () => { DamageMonsterOrPlayerChoice(who, 1, null, ChoiceSetRedCandleHit); return true; };
            PushChainLink(link);
            pushed = true;
        }
        return pushed;
    }

    // ---------------------------------------------------------------- Rainbow Baby

    /// <summary>Rainbow Baby: la opción se elige tocando su zona en la carta (como The Bible). 0 lootear, 1 monedas, 2 daño.</summary>
    internal void RainbowBaby(PlayerData owner, int option)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var list = new List<PlayerData>();
        foreach (var p in PlayersInTurnOrder()) if (p != null && p.health > 0) list.Add(p);
        if (option == 0) { LogGame($"Cada jugador lootea 1 ({LogCardName("Rainbow Baby")})"); DealLootCards(list, 1); } // un solo reparto en orden de turno (no varios a la vez)
        else if (option == 1) { LogGame($"Cada jugador gana 2¢ ({LogCardName("Rainbow Baby")})"); foreach (var p in list) ChangePlayerCoins(p, 2); }
        else { LogGame($"Cada jugador recibe 1 de daño ({LogCardName("Rainbow Baby")})"); foreach (var p in list) if (p.health > 0) ChangePlayerHealth(p, -1); }
    }

    // ---------------------------------------------------------------- The Wiz

    /// <summary>The Wiz: causaste daño de combate → 1 de daño a OTRO monstruo (no el que atacas) o a otro jugador. Se elige en el tablero.</summary>
    internal void BeginWizHit(PlayerData owner)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var attacked = isInCombat && combatSlot != null ? combatSlot.CurrentMonster : null;
        int mask = 0;
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (slots != null)
            for (int i = 0; i < slots.Count && i < 16; i++)
            {
                var s = slots[i];
                if (s == null || !s.HasMonster()) continue;
                var m = s.GetMonsterData();
                if (m == attacked || !IsMonsterLike(m) || IsMonsterDying(m)) continue;
                mask |= 1 << i;
            }
        if (players != null)
            foreach (var pl in players)
                if (pl != null && pl != owner && pl.health > 0 && pl.playerId >= 0 && pl.playerId < 15) mask |= 1 << (16 + pl.playerId);
        if (mask == 0) return;
        BeginChoice(owner, ChoiceSetWiz, mask, idx =>
        {
            if (idx < 0 || (mask & (1 << idx)) == 0) return;
            if (idx < 16)
            {
                var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
                if (all == null || idx >= all.Count || all[idx] == null || !all[idx].HasMonster()) return;
                var slot = all[idx];
                MonsterDamageSourceOverride = owner;
                try { MonsterSlotManager.Instance.DamageMonster(slot, 1); }
                finally { MonsterDamageSourceOverride = null; }
            }
            else
            {
                var target = players.Find(pl => pl != null && pl.playerId == idx - 16);
                if (target != null && target.health > 0) ChangePlayerHealth(target, -1);
            }
        });
    }
}
