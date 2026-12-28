using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Monstruos del lote 11: The Haunt, The Duke of Flies, Stoney, Wizoob, The Lamb, We Need To Go Deeper!</summary>
public partial class GameManager
{
    internal const int KindWizoob = 64;        // Wizoob: jugador que destruye un alma que controle
    internal const int KindLambPlayer = 65;    // The Lamb: otro jugador que le da un alma al activo
    internal const int KindLambSoul = 66;      // The Lamb: alma que ese jugador entrega
    internal const int KindDeeperMonster = 67; // We Need To Go Deeper!: monstruos del descarte a la cima del mazo (repetible, "Terminar")

    // ---------------------------------------------------------------- Bonus temporal de dado a un monstruo

    /// <summary>+N al dado de un monstruo hasta el final del turno (The Haunt).</summary>
    internal void ApplyTempDiceBuff(CardData m, int delta)
    {
        if (m == null || delta == 0) return;
        m.diceRequirement += delta;
        _pendingTempDiceBuffs.Add(new KeyValuePair<CardData, int>(m, delta));
        if (MonsterSlotManager.Instance != null)
            foreach (var slot in MonsterSlotManager.Instance.GetAllSlots())
                if (slot != null && slot.HasMonster() && slot.GetMonsterData() == m) slot.UpdateDiceDisplay();
        OnMonsterDiceChanged?.Invoke(m);
    }

    // ---------------------------------------------------------------- The Haunt

    /// <summary>Veces que cada monstruo recibió daño este turno (se vacía al final del turno, junto con los bonus de dado).</summary>
    private readonly Dictionary<CardData, int> _damageHitsThisTurn = new Dictionary<CardData, int>();

    private void TrackMonsterDamageHit(CardData monster)
    {
        if (monster != null && monster.diceGainOnDamage > 0 && monster.health > 0) ApplyTempDiceBuff(monster, monster.diceGainOnDamage);
        if (monster != null && monster.damagedNextAttackMod != 0) AddNextAttackRollMod(GetCurrentPlayer(), monster.damagedNextAttackMod, monster); // Polycephalus: -2 a la próxima tirada de ataque del turno // Fistula: +1 al dado hasta el final del turno
        if (monster == null || monster.diceGainEveryOtherDamage <= 0 || monster.health <= 0) return;
        _damageHitsThisTurn.TryGetValue(monster, out int n);
        n++;
        _damageHitsThisTurn[monster] = n;
        if (n % 2 == 0) ApplyTempDiceBuff(monster, monster.diceGainEveryOtherDamage); // cada segunda vez: +1 al dado hasta el final del turno
    }

    // ---------------------------------------------------------------- The Duke of Flies

    private int _noMonsterPreventRoll;

    /// <summary>"Cada vez que esto fuera a recibir daño, el jugador activo tira- 1: previene ese daño". El daño queda retenido
    /// (como Guppy's Hairball) hasta la tirada; devuelve true si lo retuvo (el que llamó no debe aplicarlo).</summary>
    internal bool TryBeginMonsterPreventRoll(MonsterSlot slot, CardData monster, int damage)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || slot == null || monster == null || damage <= 0) return false;
        if (monster.preventDamageRollMax <= 0 || _noMonsterPreventRoll > 0) return false;
        _pendingDamageReplacements++;
        int epoch = _replacementEpoch;
        bool done = false;
        System.Action<int> finish = v =>
        {
            if (done) return;
            done = true;
            if (epoch != _replacementEpoch) return; // se abortó el turno: el daño retenido ya no se aplica
            _pendingDamageReplacements = Mathf.Max(0, _pendingDamageReplacements - 1);
            if (v >= 1 && v <= monster.preventDamageRollMax)
            {
                ShowLocalHint($"{monster.cardName}: ¡daño prevenido!");
                return;
            }
            if (slot == null || slot.CurrentMonster != monster || IsMonsterDying(monster) || MonsterSlotManager.Instance == null) return;
            _noMonsterPreventRoll++;
            try { MonsterSlotManager.Instance.DamageMonster(slot, damage); }
            finally { _noMonsterPreventRoll = Mathf.Max(0, _noMonsterPreventRoll - 1); }
        };
        // El efecto entra en la cadena como eslabón del monstruo (con su carta: clic = vista previa) y al resolverse el activo tira
        var roller = GetCurrentPlayer();
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = roller, card = monster, label = $"{monster.cardName}: tira- 1: previene ese daño" };
        link.resolve = () =>
        {
            OnPassiveItemTriggered?.Invoke(roller, monster);
            RollDice(6, v => finish(v), roller);
            return true;
        };
        PushChainLink(link);
        StartCoroutine(MonsterPreventRollFallback(() => done, () => finish(0)));
        return true;
    }

    private IEnumerator MonsterPreventRollFallback(System.Func<bool> isDone, System.Action apply)
    {
        float t = 0f;
        while (!isDone() && t < GameClock.NoLimit) { t += GameClock.DeltaTime; yield return null; }
        if (!isDone()) apply(); // la tirada nunca llegó: se aplica el daño original
    }

    /// <summary>Un monstruo que vuelve del descarte al mazo vuelve con sus valores impresos (vida, ataque, dado).</summary>
    internal static void ResetMonsterToPrinted(CardData m)
    {
        if (m == null || m.sourceScriptableObject == null) return;
        m.health = m.sourceScriptableObject.health;
        m.roomHealthBonus = 0;
        m.attackDamage = m.sourceScriptableObject.attackDamage;
        m.diceRequirement = m.sourceScriptableObject.diceRequirement;
    }

    // ---------------------------------------------------------------- Stoney

    /// <summary>¿El monstruo de este espacio no puede ser atacado? (Stoney). Con 'hint' avisa al jugador local.</summary>
    public bool SlotCannotBeAttacked(MonsterSlot slot, bool hint)
    {
        var m = slot != null ? slot.GetMonsterData() : null;
        if (m == null || !m.cannotBeAttacked) return false;
        if (hint) DenyHint($"{m.cardName} no puede ser atacado");
        return true;
    }

    /// <summary>Murió un monstruo: los que "mueren cuando otro monstruo muera" (Stoney) mueren también (recompensa para el activo).</summary>
    internal void OnAnyMonsterDied(CardData dead)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || dead == null || MonsterSlotManager.Instance == null) return;
        LogMonsterDied(dead);
        var doomed = new List<CardData>();
        foreach (var m in VisibleMonsters())
            if (m != null && m != dead && m.diesWhenOtherMonsterDies && m.health > 0 && !IsMonsterDying(m)) doomed.Add(m);
        if (doomed.Count > 0) StartCoroutine(KillDoomedMonsters(doomed));
    }

    private IEnumerator KillDoomedMonsters(List<CardData> doomed)
    {
        yield return new WaitForSeconds(0.6f); // deja ver primero la muerte del otro monstruo
        foreach (var m in doomed)
        {
            if (m == null || m.health <= 0 || IsMonsterDying(m) || MonsterSlotManager.Instance == null) continue;
            MonsterSlot slot = null;
            foreach (var s in MonsterSlotManager.Instance.GetAllSlots())
                if (s != null && s.CurrentMonster == m) { slot = s; break; }
            if (slot == null) continue;
            m.health = 0;
            slot.UpdateHealthDisplay();
            MonsterSlotManager.Instance.DefeatMonster(slot, GetCurrentPlayer());
            yield return new WaitForSeconds(0.3f);
        }
    }

    // ---------------------------------------------------------------- Wizoob

    /// <summary>¿Algún jugador (salvo 'except') tiene almas?</summary>
    internal bool AnyPlayerHasSouls(PlayerData except)
    {
        if (players == null) return false;
        foreach (var o in players) if (o != null && o != except && o.souls > 0) return true;
        return false;
    }

    /// <summary>Wizoob: el jugador activo elige a un jugador (con almas); ese jugador destruye un alma que controle.</summary>
    internal void BeginActiveChoosesSoulDestroy()
    {
        var chooser = GetCurrentPlayer();
        if (chooser == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var opts = new List<PlayerData>();
        foreach (var o in players) if (o != null && o.souls > 0) opts.Add(o);
        if (opts.Count == 0) return;
        BeginPlayerPick(chooser, opts, i =>
        {
            var who = i >= 0 && i < opts.Count ? opts[i] : opts[Random.Range(0, opts.Count)]; // obligatorio: sin respuesta, al azar
            if (who != null && who.souls > 0) BeginDestroyOwnSoul(who);
        }, KindWizoob);
    }

    // ---------------------------------------------------------------- The Lamb

    private PlayerData _lambReceiver;

    /// <summary>The Lamb: el jugador activo PUEDE elegir a otro jugador (con almas); ese le da un alma que controle (la elige quien la da).</summary>
    internal void BeginLambSoulGift()
    {
        var receiver = GetCurrentPlayer();
        if (receiver == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var opts = new List<PlayerData>();
        foreach (var o in players) if (o != null && o != receiver && o.souls > 0) opts.Add(o);
        if (opts.Count == 0) return;
        BeginPlayerPick(receiver, opts, i =>
        {
            if (i < 0 || i >= opts.Count) return; // "puede": sin elección no pasa nada
            var giver = opts[i];
            if (giver == null || giver.souls <= 0) return;
            var cards = new List<CardData>();
            foreach (var c in giver.soulCards) if (c != null) cards.Add(c);
            if (cards.Count <= 1) { StealSoul(receiver, giver, cards.Count == 1 ? cards[0] : null); return; }
            _lambReceiver = receiver;
            BeginCardPick(giver, cards, k =>
            {
                var c = k >= 0 && k < cards.Count ? cards[k] : cards[Random.Range(0, cards.Count)];
                StealSoul(receiver, giver, c);
                _lambReceiver = null;
            }, KindLambSoul);
        }, KindLambPlayer);
    }

    internal string LambReceiverName => _lambReceiver != null ? _lambReceiver.playerName : "el jugador activo";

    // ---------------------------------------------------------------- We Need To Go Deeper!

    /// <summary>Monstruos del descarte que puede devolver We Need To Go Deeper!: solo monstruos normales (ni eventos ni maldiciones), el más reciente primero.</summary>
    private List<CardData> DeeperOptions()
    {
        var list = new List<CardData>();
        var pile = GetDiscardPile(CardType.Monster);
        if (pile == null) return list;
        for (int i = pile.Count - 1; i >= 0; i--)
        {
            var c = pile[i];
            if (c != null && c.cardType == CardType.Monster && c.monsterKind == MonsterKind.Normal) list.Add(c);
        }
        return list;
    }

    internal bool HasDeeperTarget() => DeeperOptions().Count > 0;

    internal void BeginWeNeedToGoDeeper(PlayerData chooser)
    {
        if (NetworkPrototypeHelper.IsRemoteClient) return;
        if (chooser == null) chooser = GetCurrentPlayer();
        if (chooser == null || DeeperOptions().Count == 0) return;
        StartCoroutine(Busy(DeeperRoutine(chooser)));
    }

    /// <summary>Un solo panel: se eligen los monstruos en orden (1 = la cima) y se ponen sobre el mazo de monstruos.</summary>
    private IEnumerator DeeperRoutine(PlayerData chooser)
    {
        var opts = DeeperOptions();
        if (opts.Count == 0) yield break;
        int? pick = null;
        int[] order = null;
        BeginCardPick(chooser, opts, i => { order = TakePickListAnswer(); pick = i; }, KindDeeperMonster);
        float t = 0f;
        while (!pick.HasValue && t < CardDecisionTimeoutSeconds + 5f) { t += GameClock.DeltaTime; yield return null; }
        if (!pick.HasValue || pick.Value < 0 || order == null || order.Length == 0) yield break;
        var chosen = new List<CardData>();
        foreach (int idx in order)
            if (idx >= 0 && idx < opts.Count && !chosen.Contains(opts[idx])) chosen.Add(opts[idx]);
        // Se apilan del último al primero: el elegido con el 1 queda en la cima
        for (int k = chosen.Count - 1; k >= 0; k--)
        {
            var c = chosen[k];
            var pile = GetDiscardPile(CardType.Monster);
            if (pile == null || !pile.Remove(c)) continue;
            ResetMonsterToPrinted(c); // vuelve sano (si no, sale del mazo con la vida que tenía al morir)
            GetDeck(DeckType.Monster).Insert(0, c); // cima del mazo de monstruos = índice 0
            OnPileMoved?.Invoke(1, (int)CardType.Monster, c.cardId);
            yield return StartCoroutine(PileMoveVisualRoutine(1, c, CardType.Monster));
        }
    }
}
