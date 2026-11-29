using UnityEngine;

namespace BarOwner.Player
{
    /// <summary>
    /// Physics layers: players walk through customers and staff (no getting stuck in a crowd or behind
    /// a barmaid), but everything else still collides. The scene builder creates the layers; this
    /// turns off Player↔NPC collisions when the game starts.
    /// </summary>
    public static class GameLayers
    {
        public const int PlayerIndex = 8;
        public const int NpcIndex = 9;
        public const string PlayerName = "Player";
        public const string NpcName = "NPC";
        /// <summary>Your own body: hidden from your own camera, but mirrors (and shadows-free cameras) can see it.</summary>
        public const int OwnBodyIndex = 12;
        public const string OwnBodyName = "OwnBody";

        public static int Player => LayerMask.NameToLayer(PlayerName);
        public static int Npc => LayerMask.NameToLayer(NpcName);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void Apply()
        {
            int player = Player, npc = Npc;
            if (player >= 0 && npc >= 0) Physics.IgnoreLayerCollision(player, npc, true);
            // Players walk through each other too (bumping in a busy bar just gets you stuck).
            if (player >= 0) Physics.IgnoreLayerCollision(player, player, true);
        }
    }
}
