using UnityEngine;

/// <summary>The Bible: elige uno: destruye una maldición / cancela tu ataque / mata a un monstruo llamado Mom!, Mom's Heart! o It Lives!</summary>
[CreateAssetMenu(fileName = "BibleEffect", menuName = "Four Souls/Effects/The Bible")]
public class BibleEffect : CardEffect
{
    [Tooltip("-1 = menú para elegir; 0 = destruir una maldición; 1 = cancelar tu ataque; 2 = matar a Mom!/Mom's Heart!/It Lives! (un botón por opción en la preview)")]
    public int option = -1;
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        if (option < 0) gameManager.BeginBible(player);
        else gameManager.ApplyBibleOption(player, option);
    }

    public override bool CanPlayNow(GameManager gameManager, PlayerData owner)
    {
        if (gameManager == null) return false;
        int mask = gameManager.BibleOptionsMask(owner);
        return option < 0 ? mask != 0 : (mask & (1 << option)) != 0; // el botón de una opción que no se puede hacer queda bloqueado
    }

    public override string GetDescription() => "Elige uno: destruye una maldición, cancela tu ataque o mata a Mom!, Mom's Heart! o It Lives!";
}
