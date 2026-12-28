using UnityEngine;

/// <summary>Tesoros del lote P: Mutant Spider. (Libra usa SetRollValueEffect; P.H.D., Mom's Eye Shadow, Magnet y Mama Haunt van por código.)</summary>
[CreateAssetMenu(fileName = "TreasurePEffect", menuName = "Four Souls/Effects/Tesoros P")]
public class TreasurePEffect : CardEffect
{
    public enum Mode { MutantSpider = 0 }
    public Mode mode = Mode.MutantSpider;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        switch (mode)
        {
            case Mode.MutantSpider: gameManager.ActivateMutantSpider(player); break;
        }
    }

    public override string GetDescription() => "La próxima vez que un jugador fuera a tirar un dado, tira 4 y tú eliges el resultado";
}
