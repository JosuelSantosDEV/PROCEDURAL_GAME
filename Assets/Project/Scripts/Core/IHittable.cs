using UnityEngine;

namespace PROCEDURAL_GAME.Core
{
    /// <summary>
    /// Algo que os golpes do jogador acertam (zumbis hoje; outros inimigos ou objetos quebráveis depois). Fica no mesmo objeto do
    /// colisor ou num pai dele: o golpe procura com GetComponentInParent.
    /// </summary>
    public interface IHittable
    {
        /// <summary>Recebe um golpe de <paramref name="damage"/> (unidades de vida do alvo) vindo de <paramref name="attackerPosition"/>. Falso = não contou (já morto, por exemplo).</summary>
        bool ReceiveHit(float damage, Vector3 attackerPosition);
    }
}
