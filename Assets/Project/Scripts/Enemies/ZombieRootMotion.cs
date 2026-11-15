using UnityEngine;

namespace PROCEDURAL_GAME.Enemies
{
    /// <summary>
    /// Fica no objeto do Animator (o filho "Model" do zumbi), o único que recebe OnAnimatorMove. Tendo este método, o Unity não aplica o
    /// root motion sozinho: entrega o deslocamento do clipe ao <see cref="Zombie"/>, que decide se move (só nas ações) e cola no relevo.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public sealed class ZombieRootMotion : MonoBehaviour
    {
        private Animator animator;
        private Zombie zombie;

        private void Awake()
        {
            animator = GetComponent<Animator>();
            zombie = GetComponentInParent<Zombie>();
        }

        private void OnAnimatorMove()
        {
            if (zombie != null) zombie.ApplyRootMotion(animator.deltaPosition);
        }
    }
}
