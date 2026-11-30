using UnityEngine;

namespace PROCEDURAL_GAME.World
{
    /// <summary>
    /// Marca um colisor como CHÃO FIRME: o terreno (chunks) e as pedras (colisor por malha). O PlayerMovement usa para separar o chão
    /// dos troncos: só de troncos o corpo escorrega quando fica apoiado numa parte íngreme, e só numa batida em tronco no ar o
    /// embalo do salto acaba. No chão firme vale o CharacterController normal (sobe até o 'Slope Limit', degraus até o 'Step Offset'
    /// e fica parado em cima, mesmo numa parte inclinada da pedra).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class WalkableSurface : MonoBehaviour
    {
        /// <summary>Verdadeiro no terreno (chunks); falso nas pedras. Os zumbis só ignoram como "chão" as rampas do terreno.</summary>
        public bool IsTerrain { get; set; }
    }
}
