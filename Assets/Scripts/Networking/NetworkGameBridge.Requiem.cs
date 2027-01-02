using Unity.Netcode;

/// <summary>Lote T (Requiem): objetos que se dan vuelta (Anima Sola), silencios (Dead Weight) y personajes que se dan vuelta (Flip).</summary>
public partial class NetworkGameBridge
{
    private void SubscribeRequiem(GameManager gm)
    {
        gm.OnItemFlipChanged += Server_OnItemFlipChanged;
        gm.OnCardSilenced += Server_OnCardSilenced;
        gm.OnCharacterFlipped += Server_OnCharacterFlipped;
    }

    private void UnsubscribeRequiem(GameManager gm)
    {
        gm.OnItemFlipChanged -= Server_OnItemFlipChanged;
        gm.OnCardSilenced -= Server_OnCardSilenced;
        gm.OnCharacterFlipped -= Server_OnCharacterFlipped;
    }

    private void Server_OnItemFlipChanged(PlayerData owner, CardData item, bool on)
    {
        if (!IsServer || owner == null || item == null) return;
        ItemFlipClientRpc(PlayerIndex(owner), item.cardId, on);
    }

    [ClientRpc]
    private void ItemFlipClientRpc(int playerIndex, int cardId, bool on)
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        gm.Network_MirrorItemFlip(gm.GetPlayer(playerIndex), cardId, on);
    }

    private void Server_OnCardSilenced(int kind, int a, int cardId, bool on)
    {
        if (!IsServer) return;
        SilenceClientRpc(kind, a, cardId, on);
    }

    [ClientRpc]
    private void SilenceClientRpc(int kind, int a, int cardId, bool on)
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        gm.Network_MirrorSilence(kind, a, cardId, on);
    }

    private void Server_OnCharacterFlipped(PlayerData p, int type)
    {
        if (!IsServer || p == null) return;
        CharacterFlipClientRpc(PlayerIndex(p), type);
    }

    [ClientRpc]
    private void CharacterFlipClientRpc(int playerIndex, int type)
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        gm.Network_MirrorCharacterFlip(gm.GetPlayer(playerIndex), type);
    }
}
