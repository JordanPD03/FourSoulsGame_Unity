using UnityEngine;

/// <summary>Tesoros del lote I que llaman a su rutina en GameManager (Sack Head, Spider Mod).</summary>
[CreateAssetMenu(fileName = "TreasureIEffect", menuName = "Four Souls/Effects/Treasure I (Sack Head, Spider Mod)")]
public class TreasureIEffect : CardEffect
{
    public enum Mode { SackHead = 0, SpiderMod = 1, SacredHeart = 2 }
    public Mode mode = Mode.SackHead;

    public override bool CanTriggerWith(GameManager gameManager, PlayerData owner, TriggerContext ctx)
    {
        if (mode == Mode.SpiderMod) return gameManager != null && gameManager.HasSpiderModTarget();
        return true;
    }

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        if (mode == Mode.SackHead) gameManager.BeginSackHead(player);
        else if (mode == Mode.SacredHeart) gameManager.BeginSacredHeart(player);
        else gameManager.BeginSpiderMod(player);
    }

    public override string GetDescription() => mode == Mode.SackHead ? "Mira la cima de un mazo; puedes ponerla en el fondo"
        : mode == Mode.SacredHeart ? "Puedes cambiar tu 1 por un 6"
        : "Puedes reemplazar un monstruo que no esté siendo atacado";
}
