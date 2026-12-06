using System.Collections.Generic;
using UnityEngine;

namespace PROCEDURAL_GAME.Core
{
    /// <summary>
    /// Alvo da mira assistida dos golpes do jogador (zumbis hoje). O golpe escolhe o alvo pelo menor ângulo a partir da direção pedida
    /// (manete ou frente do corpo), vira o corpo para ele e chega o passo que falta. Quem implementa se registra em <see cref="AimTargets"/>
    /// enquanto está ativo, então a busca não usa física.
    /// </summary>
    public interface IAimTarget
    {
        /// <summary>Pode ser alvo agora (vivo e acertável).</summary>
        bool IsAimable { get; }

        /// <summary>Caído no chão: o golpe contra ele é o pisão.</summary>
        bool IsLyingDown { get; }

        /// <summary>Ponto do corpo para onde mirar (de pé: o meio do corpo; caído: o tronco), no mundo.</summary>
        Vector3 AimPoint { get; }

        /// <summary>Raio do corpo em volta do <see cref="AimPoint"/> no plano (m): de pé, a cápsula; caído, 0 (o ponto já é o tronco).</summary>
        float AimRadius { get; }

        /// <summary>Quem recebe o golpe.</summary>
        IHittable Hittable { get; }

        /// <summary>Transform do alvo (para não bloquear a linha de visão com o próprio corpo dele).</summary>
        Transform Root { get; }

        /// <summary>
        /// Distância (m) de um ponto à superfície do corpo, negativa = dentro. De pé, a cápsula; caído, o tronco e as pernas deitados. O
        /// golpe usa para acertar o corpo caído, que fica longe da cápsula de pé.
        /// </summary>
        float DistanceToBody(Vector3 point);
    }

    /// <summary>Alvos ativos agora (cada um entra em OnEnable e sai em OnDisable).</summary>
    public static class AimTargets
    {
        private static readonly List<IAimTarget> all = new List<IAimTarget>();

        public static IReadOnlyList<IAimTarget> All => all;

        public static void Register(IAimTarget target)
        {
            if (target != null && !all.Contains(target)) all.Add(target);
        }

        public static void Unregister(IAimTarget target)
        {
            all.Remove(target);
        }
    }
}
