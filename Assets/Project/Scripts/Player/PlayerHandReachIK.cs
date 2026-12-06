using UnityEngine;

namespace PROCEDURAL_GAME.Player
{
    /// <summary>
    /// Leva o callback OnAnimatorIK (que só chega ao objeto do Animator, o "Model") ao <see cref="PlayerActions"/>: ao pegar algo do chão,
    /// a mão vai por IK até o objeto no ponto mais baixo do agachar e depois volta à animação (o IK só vale nesse trecho). Usa a camada 0,
    /// cujo "IK Pass" o menu Setup Player Model já liga para os pés (PlayerFootIK).
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public class PlayerHandReachIK : MonoBehaviour
    {
        private Animator animator;
        private PlayerActions actions;

        private void Awake()
        {
            animator = GetComponent<Animator>();
            actions = GetComponentInParent<PlayerActions>();
        }

        private void OnAnimatorIK(int layerIndex)
        {
            if (layerIndex != 0 || actions == null) return;

            bool active = actions.TryGetHandReach(out AvatarIKGoal hand, out Vector3 target, out float weight);
            animator.SetIKPositionWeight(AvatarIKGoal.RightHand, active && hand == AvatarIKGoal.RightHand ? weight : 0f);
            animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, active && hand == AvatarIKGoal.LeftHand ? weight : 0f);
            if (active) animator.SetIKPosition(hand, target);
        }
    }
}
