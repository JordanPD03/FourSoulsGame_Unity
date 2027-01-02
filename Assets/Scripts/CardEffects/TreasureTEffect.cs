using UnityEngine;

/// <summary>Objetos iniciales del lote de personajes T (Requiem): Anima Sola, Gello, Dead Weight y Abyss.</summary>
[CreateAssetMenu(fileName = "TreasureTEffect", menuName = "Four Souls/Effects/Tesoros T")]
public class TreasureTEffect : CardEffect
{
    public enum Mode { AnimaSolaFlip = 0, Gello = 1, DeadWeightSilence = 2, AbyssDestroy = 3 }
    public Mode mode = Mode.AnimaSolaFlip;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null || player == null) return;
        switch (mode)
        {
            case Mode.AnimaSolaFlip: gameManager.BeginAnimaSola(player, card); break;
            case Mode.Gello: gameManager.BeginGello(player); break;
            case Mode.DeadWeightSilence: gameManager.BeginDeadWeight(player); break;
            case Mode.AbyssDestroy: gameManager.BeginAbyss(player, card); break;
        }
    }

    public override bool CanPlayNow(GameManager gameManager, PlayerData owner)
    {
        if (gameManager == null) return false;
        switch (mode)
        {
            case Mode.Gello: return gameManager.GelloCanUse();                 // solo con un monstruo siendo atacado
            case Mode.DeadWeightSilence: return gameManager.DeadWeightHasTargets();
            case Mode.AbyssDestroy: return gameManager.AbyssHasTargets(owner);
            default: return true;
        }
    }

    public override string GetDescription() =>
        mode == Mode.AnimaSolaFlip ? "Voltea este objeto (aparece The Revenant, que puede ser atacado)"
        : mode == Mode.Gello ? "Cura al monstruo atacado a su vida máxima y causa ese daño a otro monstruo"
        : mode == Mode.DeadWeightSilence ? "Silencia un monstruo o un objeto no eterno"
        : "Destruye un objeto que controlas: pon un contador sobre Abyss";
}
