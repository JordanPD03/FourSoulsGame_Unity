using UnityEngine;

/// <summary>Tesoros del lote L que llaman a su rutina en GameManager.</summary>
[CreateAssetMenu(fileName = "TreasureLEffect", menuName = "Four Souls/Effects/Treasure L (Poop, Polaroid...)")]
public class TreasureLEffect : CardEffect
{
    public enum Mode { PoopPrevent = 0, Polaroid = 1, TwoOfClubs = 2, Shovel = 3 }
    public Mode mode = Mode.PoopPrevent;

    public override bool CanPlayNow(GameManager gameManager, PlayerData owner)
    {
        if (gameManager == null) return false;
        if (mode == Mode.Shovel) return gameManager.HasShovelTarget();
        return true;
    }

    public override bool CanTriggerWith(GameManager gameManager, PlayerData owner, TriggerContext ctx)
    {
        if (gameManager == null) return false;
        if (mode == Mode.Polaroid) return gameManager.PolaroidReady(owner);
        return true;
    }

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        switch (mode)
        {
            case Mode.PoopPrevent: gameManager.AddDamagePrevention(player, 1); break;
            case Mode.Polaroid: gameManager.ResolvePolaroid(player); break;
            case Mode.TwoOfClubs: gameManager.BeginTwoOfClubs(player); break;
            case Mode.Shovel: gameManager.BeginShovel(player); break;
        }
    }

    public override string GetDescription()
    {
        switch (mode)
        {
            case Mode.PoopPrevent: return "Previene el próximo 1 de daño este turno";
            case Mode.Polaroid: return "Con 0 cartas de Loot en la mano: lootea 2";
            case Mode.TwoOfClubs: return "Un jugador lootea el doble hasta el final del turno";
            default: return "Pon un monstruo (no evento) del descarte sobre la cima del mazo";
        }
    }
}
