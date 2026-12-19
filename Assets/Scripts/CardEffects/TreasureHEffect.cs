using UnityEngine;

/// <summary>Tesoros del lote H que llaman a su rutina en GameManager (Restock, Remote Detonator, Razor Blade, Potato Peeler, Placebo, Pay To Play, Pandora's Box).</summary>
[CreateAssetMenu(fileName = "TreasureHEffect", menuName = "Four Souls/Effects/Treasure H (Restock, Placebo...)")]
public class TreasureHEffect : CardEffect
{
    public enum Mode { Restock = 0, RemoteDetonator = 1, RazorBlade = 2, PotatoPeeler = 3, Placebo = 4, PayToPlay = 5, PandorasBox = 6 }
    public Mode mode = Mode.Restock;

    public override bool CanPlayNow(GameManager gameManager, PlayerData owner)
    {
        if (gameManager == null) return false;
        switch (mode)
        {
            case Mode.RemoteDetonator: return gameManager.HasDetonatorTarget();
            case Mode.Placebo: return gameManager.HasPlaceboTarget();
            case Mode.PayToPlay: return gameManager.HasPayToPlayTarget(owner);
            default: return true;
        }
    }

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        switch (mode)
        {
            case Mode.Restock: gameManager.BeginRestock(player); break;
            case Mode.RemoteDetonator: gameManager.BeginRemoteDetonator(player); break;
            case Mode.RazorBlade: gameManager.BeginRazorBlade(player); break;
            case Mode.PotatoPeeler: gameManager.BeginPotatoPeeler(); break;
            case Mode.Placebo: gameManager.BeginPlacebo(player, card); break;
            case Mode.PayToPlay: gameManager.BeginPayToPlay(player); break;
            case Mode.PandorasBox: gameManager.BeginPandorasBox(player, card); break;
        }
    }

    public override string GetDescription()
    {
        switch (mode)
        {
            case Mode.Restock: return "Pon objetos de la tienda en el descarte";
            case Mode.RemoteDetonator: return "Cada jugador vota un objeto: se destruye el más votado";
            case Mode.RazorBlade: return "Causa 1 de daño a un jugador";
            case Mode.PotatoPeeler: return "Pon la cima de cada mazo en el descarte";
            case Mode.Placebo: return "Copia una habilidad ↷ de un objeto no eterno";
            case Mode.PayToPlay: return "Roba un objeto no eterno de un jugador";
            default: return "Destruye esto y tira: premio según el resultado";
        }
    }
}
