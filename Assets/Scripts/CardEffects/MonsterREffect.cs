using UnityEngine;

/// <summary>Monstruos del lote R: Cursed Globin (cada monstruo se cura) y Curse of Impulse (desactiva todo al final del turno).</summary>
[CreateAssetMenu(fileName = "MonsterREffect", menuName = "Four Souls/Effects/Monstruos R")]
public class MonsterREffect : CardEffect
{
    public enum Mode { HealAllMonsters = 0, ImpulseTapAll = 1, HolyBonyRearrange = 2, SelfPrevent = 3, EventBecomesSoul = 4 }
    public Mode mode = Mode.HealAllMonsters;
    public int amount = 2;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        switch (mode)
        {
            case Mode.HealAllMonsters: gameManager.HealAllMonsters(amount, card); break;
            case Mode.ImpulseTapAll: if (player != null) gameManager.ImpulseTapAll(player); break;
            case Mode.HolyBonyRearrange: if (player != null) gameManager.BeginHolyBony(player, card, amount); break;
            case Mode.SelfPrevent: if (player != null) gameManager.AddDamagePrevention(player, amount); break;
            case Mode.EventBecomesSoul: if (player != null) gameManager.EventBecomesSoul(player, card); break;
        }
    }

    public override string GetDescription() =>
        mode == Mode.HealAllMonsters ? $"Cada monstruo se cura en {amount}"
        : mode == Mode.ImpulseTapAll ? "Desactiva cada objeto que controles y a tu personaje"
        : mode == Mode.HolyBonyRearrange ? $"Puede mirar las {amount} cartas de la cima de un mazo y ponerlas en cualquier orden"
        : mode == Mode.SelfPrevent ? $"Previene los próximos {amount} de daño que fueras a recibir este turno"
        : "Esto se convierte en un alma, gánala";
}
