using UnityEngine;

/// <summary>
/// Trinket (Broken Ankh): cuando ibas a morir, tira un dado; con 'threshold' o más previene la muerte (el jugador se queda con 1 de vida);
/// si es su turno, además se cancela todo lo que no se haya resuelto y el turno termina. Es un REEMPLAZO del daño letal.
/// </summary>
[CreateAssetMenu(fileName = "BrokenAnkhEffect", menuName = "Four Souls/Effects/Trinket - Broken Ankh")]
public class BrokenAnkhEffect : CardEffect
{
    [Range(2, 6)] public int threshold = 6;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        var ctx = gameManager.CurrentTrigger; // se captura ahora: la tirada resuelve después, en otro eslabón
        if (ctx == null || ctx.applyGain == null) return;
        int damage = ctx.amount;
        int th = threshold;
        gameManager.RollDice(6, result =>
        {
            if (result >= th)
            {
                ctx.applyGain(Mathf.Max(0, player.health - 1)); // sobrevive con 1 de vida (se cura al terminar el turno)
                gameManager.CancelEverythingAndEndTurn(player);
            }
            else ctx.applyGain(damage); // muere normalmente
        }, player);
    }

    public override string GetDescription() => $"Tira: {threshold}+ previene la muerte";
}
