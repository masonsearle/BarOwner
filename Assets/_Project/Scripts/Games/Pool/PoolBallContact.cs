using UnityEngine;

namespace BarOwner.Games.Pool
{
    /// <summary>On the white: tells the table the first ball it touches each shot (for fouls). Server only matters.</summary>
    public class PoolBallContact : MonoBehaviour
    {
        [SerializeField] private PoolTable table;

        private void OnCollisionEnter(Collision collision)
        {
            if (table != null && table.IsServer) table.ServerCueTouched(collision.collider.transform);
        }
    }
}
