using UnityEngine;

/// <summary>Tesoros del lote M: Divorce Papers, Abaddon, Athame y 1-Up!.</summary>
[CreateAssetMenu(fileName = "TreasureMEffect", menuName = "Four Souls/Effects/Tesoros M")]
public class TreasureMEffect : CardEffect
{
    public enum Mode { DivorcePapers = 0, AbaddonDie = 1, Athame = 2, OneUp = 3 }
    public Mode mode = Mode.DivorcePapers;
    [Tooltip("Athame: cartas de Loot que descarta el jugador elegido")] public int count = 2;

    public override bool CanPlayNow(GameManager gameManager, PlayerData owner)
    {
        if (gameManager == null) return false;
        switch (mode)
        {
            case Mode.DivorcePapers: return gameManager.HasOtherLivingPlayer(owner);
            case Mode.Athame: return gameManager.HasPlayerWithLoot();
            default: return true;
        }
    }

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        switch (mode)
        {
            case Mode.DivorcePapers: gameManager.BeginDivorcePapers(player, card); break;
            case Mode.AbaddonDie: gameManager.AbaddonKill(player, card); break;
            case Mode.Athame: gameManager.BeginAthame(player, count); break;
            case Mode.OneUp: gameManager.OneUpSave(player, card); break;
        }
    }

    public override string GetDescription()
    {
        switch (mode)
        {
            case Mode.DivorcePapers: return "Destruye esto: otro jugador te da la mitad de sus ¢ y de sus cartas de Loot, y luego un objeto no eterno";
            case Mode.AbaddonDie: return "Recibiste daño: mueres";
            case Mode.Athame: return $"Un jugador descarta {count} cartas de Loot";
            default: return "Previene la muerte, cúrate por completo y cancela tu ataque; puedes atacar una vez adicional";
        }
    }
}
