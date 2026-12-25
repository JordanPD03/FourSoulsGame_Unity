using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Social Goals!: la habitación lleva la cuenta de 5 metas comunes (todos los jugadores suman). No se puede descartar ni
/// pasar hasta completar 4; al completar la 4ª, cada jugador gana +2 tesoros (en orden de turno, empezando por el activo).
/// Meta 3 (dar 6¢ o más a otro jugador de una vez) queda pendiente hasta que exista la mecánica de dar monedas.
/// La cuenta la lleva el servidor (u offline) y se refleja en los clientes (preview y contador del tablero).
/// </summary>
public partial class GameManager
{
    public const int SocialGoalCount = 5;
    public static readonly int[] SocialGoalTargets = { 5, 3, 6, 3, 3 }; // loot jugadas, monstruos muertos, ¢ dadas de una vez, compras, seises
    public const int SocialGoalsNeeded = 4;

    private readonly int[] _socialGoals = new int[SocialGoalCount];
    private bool _socialGoalsRewarded;

    /// <summary>Servidor → clientes (y la UI local): cambió el progreso de Social Goals (empaquetado, ver PackSocialGoals).</summary>
    public event Action<int> OnSocialGoalsChanged;

    public bool SocialGoalsActive => currentRoom != null && currentRoom.roomPassive == RoomPassive.SocialGoals;
    public int SocialGoalProgress(int i) => i >= 0 && i < SocialGoalCount ? _socialGoals[i] : 0;
    public bool SocialGoalDone(int i) => i >= 0 && i < SocialGoalCount && _socialGoals[i] >= SocialGoalTargets[i];

    public int SocialGoalsCompleted
    {
        get { int n = 0; for (int i = 0; i < SocialGoalCount; i++) if (SocialGoalDone(i)) n++; return n; }
    }

    /// <summary>Social Goals bloquea su descarte (y la consulta de pasar de habitación) hasta completar 4 metas.</summary>
    public bool SocialGoalsLocked => SocialGoalsActive && SocialGoalsCompleted < SocialGoalsNeeded;

    /// <summary>Entra una habitación: si es Social Goals, la cuenta empieza de cero.</summary>
    private void ResetSocialGoalsFor(CardData room)
    {
        if (room == null || room.roomPassive != RoomPassive.SocialGoals) return;
        for (int i = 0; i < SocialGoalCount; i++) _socialGoals[i] = 0;
        _socialGoalsRewarded = false;
        OnSocialGoalsChanged?.Invoke(PackSocialGoals());
    }

    private int PackSocialGoals()
    {
        int v = 0;
        for (int i = 0; i < SocialGoalCount; i++) v |= Mathf.Clamp(_socialGoals[i], 0, 63) << (i * 6);
        if (_socialGoalsRewarded) v |= 1 << 30;
        return v;
    }

    internal void Network_MirrorSocialGoals(int packed)
    {
        for (int i = 0; i < SocialGoalCount; i++) _socialGoals[i] = (packed >> (i * 6)) & 63;
        _socialGoalsRewarded = (packed & (1 << 30)) != 0;
        OnSocialGoalsChanged?.Invoke(packed);
    }

    /// <summary>Servidor: suma 'amount' a la meta 'goal' (0..4) si Social Goals está en juego.</summary>
    internal void AddSocialGoal(int goal, int amount = 1)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || !SocialGoalsActive || goal < 0 || goal >= SocialGoalCount || amount <= 0) return;
        if (_socialGoals[goal] >= SocialGoalTargets[goal]) return; // ya completada
        _socialGoals[goal] = Mathf.Min(SocialGoalTargets[goal], _socialGoals[goal] + amount);
        Debug.Log($"[Rooms] Social Goals: meta {goal + 1} = {_socialGoals[goal]}/{SocialGoalTargets[goal]} (completadas {SocialGoalsCompleted}/{SocialGoalsNeeded})");
        OnSocialGoalsChanged?.Invoke(PackSocialGoals());
        if (!_socialGoalsRewarded && SocialGoalsCompleted >= SocialGoalsNeeded) GrantSocialGoalsReward();
    }

    /// <summary>Meta 3 (pendiente): llamar cuando un jugador le dé monedas a otro en una sola vez.</summary>
    internal void NotifyCoinsGivenForSocialGoals(int amount)
    {
        if (amount >= SocialGoalTargets[2]) AddSocialGoal(2, SocialGoalTargets[2]);
    }

    private void GrantSocialGoalsReward()
    {
        _socialGoalsRewarded = true;
        OnSocialGoalsChanged?.Invoke(PackSocialGoals());
        var room = currentRoom;
        var owner = GetCurrentPlayer();
        if (room == null || owner == null) return;
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = owner, card = room, label = $"{room.cardName}: 4 metas completadas, cada jugador gana +2 tesoros" };
        link.resolve = () =>
        {
            foreach (var p in PlayersInTurnOrder()) if (p != null) GrantTreasuresStaggered(p, 2);
            RunWhenChainIdle(() => StartCoroutine(DiscardSocialGoalsWhenDone(room))); // cumplida: la habitación se va sola
            return true;
        };
        PushChainLink(link);
    }

    /// <summary>Tras repartir los tesoros (todas sus animaciones), Social Goals se descarta y se revela la siguiente habitación.</summary>
    private System.Collections.IEnumerator DiscardSocialGoalsWhenDone(CardData room)
    {
        float waited = 0f;
        while (waited < 30f && (_treasureQueueRunning || _treasureQueue.Count > 0 || TreasureRevealActive || Chain.IsRunning))
        {
            waited += Time.unscaledDeltaTime;
            yield return null;
        }
        yield return new WaitForSeconds(0.4f);
        if (currentRoom != room) yield break;
        Debug.Log($"[Rooms] {room.cardName}: 4 metas cumplidas, se descarta.");
        DiscardCurrentRoom(true);
    }
}
