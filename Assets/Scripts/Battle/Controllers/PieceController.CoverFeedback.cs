using UnityEngine;

public partial class PieceController
{
    private bool coverStateKnown;
    private bool wasProtectedByCover;
    private float nextCoverCheck; // 秒；静止棋子的方向变化仍定期刷新。
    private SpriteEffectPlayer coverEntryIcon;

    private void ResetCoverFeedback()
    {
        coverStateKnown = false;
        wasProtectedByCover = false;
        nextCoverCheck = 0f;
        if (coverEntryIcon != null) coverEntryIcon.gameObject.SetActive(false);
    }

    private void RefreshCoverFeedback()
    {
        var scene = BattleScene.Ins;
        if (scene?.BM == null || !scene.BM.IsBattleRunning || scene.TM?.IsPaused == true ||
            isDead || this is EnemyController enemy && !enemy.isActived)
        {
            coverStateKnown = false;
            return;
        }
        if (Time.time < nextCoverCheck) return;
        nextCoverCheck = Time.time + 0.05f;
        bool protectedNow = BattleCoverQuery.FindAgainstOpponents(this, transform.position) != null;
        if (coverStateKnown && protectedNow && !wasProtectedByCover) PlayCoverEntryFeedback();
        wasProtectedByCover = protectedNow;
        coverStateKnown = true;
    }

    private void PlayCoverEntryFeedback()
    {
        if (coverEntryIcon == null)
        {
            var template = Resources.Load<SpriteEffectPlayer>("Battle/ShieldIcon");
            if (template == null) return;
            coverEntryIcon = Instantiate(template, transform);
            coverEntryIcon.transform.localPosition = Vector3.up * 2.2f;
            coverEntryIcon.transform.localRotation = Quaternion.identity;
            coverEntryIcon.transform.localScale = Vector3.one * 0.3f;
        }
        coverEntryIcon.gameObject.SetActive(false);
        coverEntryIcon.gameObject.SetActive(true);
    }
}
