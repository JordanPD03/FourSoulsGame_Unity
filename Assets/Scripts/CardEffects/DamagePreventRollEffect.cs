using UnityEngine;

/// <summary>
/// Trinket (Guppy's Hairball): cuando ibas a recibir daño, tira un dado; con 'threshold' o más previene 'prevent' de ese daño.
/// Es un REEMPLAZO: el daño se retiene y, al resolver la tirada, se aplica el daño final (ctx.applyGain).
/// </summary>
[CreateAssetMenu(fileName = "DamagePreventRollEffect", menuName = "Four Souls/Effects/Trinket - Damage Prevent Roll")]
public class DamagePreventRollEffect : CardEffect
{
    [Range(2, 6)] public int threshold = 6;
    public int prevent = 1;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        var ctx = gameManager.CurrentTrigger; // se captura ahora: la tirada resuelve después, en otro eslabón
        if (ctx == null || ctx.applyGain == null) return;
        int damage = ctx.amount;
        int th = threshold, pv = prevent;
        gameManager.RollDice(6, result =>
        {
            int final = result >= th ? Mathf.Max(0, damage - pv) : damage;
            ctx.applyGain(final);
        }, player);
    }

    public override string GetDescription() => $"Tira: {threshold}+ previene {prevent} de ese daño";
}
