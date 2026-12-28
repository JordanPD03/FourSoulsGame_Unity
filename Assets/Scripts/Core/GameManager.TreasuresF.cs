using System.Collections.Generic;
using UnityEngine;

/// <summary>Tesoros del lote F: Mini Mush, Lucky Foot, Host Hat (Meat!, Ipecac, Jawbone, Greed's Gullet y Golden Razor Blade reutilizan piezas existentes).</summary>
public partial class GameManager
{
    internal const int ChoiceSetRollUpTo = 16;

    // ---------------------------------------------------------------- Mini Mush / Lucky Foot

    /// <summary>Hay una tirada pendiente que modificar ('nonAttackOnly': que no sea de ataque).</summary>
    internal bool HasRollToModify(bool nonAttackOnly, bool attackOnly = false)
    {
        var l = Chain.FindRollLinkBelow(null);
        return l != null && (!nonAttackOnly || l.rollCategory != RollCatAttack) && (!attackOnly || l.rollCategory == RollCatAttack);
    }

    /// <summary>Suma (sign +1) o resta (sign -1) hasta 'max' a la tirada pendiente: el jugador elige cuánto.</summary>
    internal void BeginRollUpTo(PlayerData player, int sign, int max, bool nonAttackOnly, bool attackOnly = false)
    {
        if (player == null || NetworkPrototypeHelper.IsRemoteClient) return;
        max = Mathf.Clamp(max, 1, 6);
        int extra = (sign > 0 ? 1 : 0) | (max << 1);
        PickRollLink(player, x => (!nonAttackOnly || x.rollCategory != RollCatAttack) && (!attackOnly || x.rollCategory == RollCatAttack), l => BeginChoice(player, ChoiceSetRollUpTo, extra, idx =>
        {
            if (idx < 0 || l.state != ChainLinkState.Pending) return;
            int delta = (sign > 0 ? 1 : -1) * (idx + 1);
            l.rollValue = Mathf.Clamp(l.rollValue + delta, 1, Mathf.Max(1, l.sides));
            l.label = $"Tirada: {l.rollValue}";
            OnChainRollChanged?.Invoke(l.id, l.rollValue, false);
            FireRollValueChanged(l);
        }));
    }

    // ---------------------------------------------------------------- Host Hat

    // Puntos de prevención (de damagePrevention) que vienen de Host Hat: al gastarse, causan 1 de daño a otro jugador
    private readonly Dictionary<PlayerData, List<CardData>> _hostHatShields = new Dictionary<PlayerData, List<CardData>>();

    /// <summary>Host Hat: previene el próximo 1 de daño este turno; si previene daño así, 1 de daño a otro jugador.</summary>
    internal void AddHostHatPrevention(PlayerData p, CardData card)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        if (!_hostHatShields.TryGetValue(p, out var list)) { list = new List<CardData>(); _hostHatShields[p] = list; }
        list.Add(card);
        AddDamagePrevention(p, 1);
    }

    /// <summary>ChangePlayerHealth: la prevención de 'p' absorbió 'absorb' puntos (se gastan primero los de Host Hat).</summary>
    private void OnDamagePreventionAbsorbed(PlayerData p, int absorb)
    {
        if (p == null || absorb <= 0 || !_hostHatShields.TryGetValue(p, out var list) || list.Count == 0) return;
        int n = Mathf.Min(absorb, list.Count);
        for (int i = 0; i < n; i++)
        {
            var src = list[0];
            list.RemoveAt(0);
            bool anyOther = false;
            foreach (var o in players) if (o != null && o != p && o.health > 0) { anyOther = true; break; }
            if (!anyOther) continue;
            var owner = p;
            var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = owner, card = src, label = (src != null ? src.cardName : "Host Hat") + ": 1 de daño a otro jugador" };
            link.resolve = () =>
            {
                if (src != null) OnPassiveItemTriggered?.Invoke(owner, src);
                DealDamageToOtherPlayerChoice(owner, 1);
                return true;
            };
            PushChainLink(link);
        }
    }

    private void ClearHostHatShields() => _hostHatShields.Clear();
}
