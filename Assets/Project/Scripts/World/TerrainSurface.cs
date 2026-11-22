using UnityEngine;

namespace PROCEDURAL_GAME.World
{
    /// <summary>
    /// Marca o colisor do TERRENO (chunks). O PlayerMovement usa para separar o chão do mundo de troncos e pedras: só destes o corpo
    /// escorrega quando fica apoiado numa parte íngreme (o relevo continua como antes).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TerrainSurface : MonoBehaviour
    {
    }
}
