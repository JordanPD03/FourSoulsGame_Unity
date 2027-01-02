using UnityEngine;

/// <summary>Objetos iniciales del lote de personajes S: Sumptorium, Hemoptysis y Spindown Dice.</summary>
[CreateAssetMenu(fileName = "TreasureSEffect", menuName = "Four Souls/Effects/Tesoros S")]
public class TreasureSEffect : CardEffect
{
    public enum Mode { SumptoriumDice = 0, HemoAttack1 = 1, HemoDamage2 = 2, SpindownDestroy = 3 }
    public Mode mode = Mode.SumptoriumDice;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null || player == null) return;
        switch (mode)
        {
            case Mode.SumptoriumDice: gameManager.BeginSumptoriumDice(player); break;
            case Mode.HemoAttack1: gameManager.BeginHemoptysisAttack(player); break;
            case Mode.HemoDamage2: gameManager.BeginHemoptysisDamage(player); break;
            case Mode.SpindownDestroy: gameManager.BeginSpindown(player); break;
        }
    }

    public override string GetDescription() =>
        mode == Mode.SumptoriumDice ? "Un monstruo gana -1 al dado hasta el final del turno"
        : mode == Mode.HemoAttack1 ? "Elige a un monstruo: su ataque se convierte en 1"
        : mode == Mode.HemoDamage2 ? "Causa 1 de daño hasta a 2 monstruos o jugadores"
        : "Destruye un objeto no eterno; si era de un jugador, este puede ganar un objeto de la tienda";
}
