using System;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed class LovePlusPasswordPage : MonoBehaviour
    {
        private LovePlusPasswordInputField input;
        private LovePlusTexturedButton confirmButton;
        private GameObject resultRoot;
        private LovePlusInformationDialog resultDialog;
        private Func<string, LovePlusPasswordResult> redeem;
        private Action closed;
        private bool closeAfterResult;

        public Func<Action, bool> TryPageTransition { get; set; }
        public bool IsVisible => gameObject.activeInHierarchy;
        public LovePlusPasswordInputField Input => input;

        public static LovePlusPasswordPage Create(Transform parent, Font font,
            Func<string, LovePlusPasswordResult> redeem, Action closed)
        {
            var root = NewFullScreen(parent, "Title Password Page");
            var page = root.AddComponent<LovePlusPasswordPage>();
            page.redeem = redeem;
            page.closed = closed;
            // Intercept input so the menu under this page cannot receive a tap.
            var blocker = root.AddComponent<Image>();
            blocker.color = Color.clear;
            var safe = NewFullScreen(root.transform, "Password Safe Area");
            safe.AddComponent<LovePlusSafeArea>();
            LovePlusTitleBar.CreateScreen(root.transform, font, "Password Title", "密码输入");
            page.input = LovePlusPasswordInputField.Create(safe.transform, font);
            var back = LovePlusTexturedButton.CreateArced(root.transform, font, "Password Back", "返回",
                Vector2.zero, true, page.Back);
            AnchorBottom(back.transform, 0);
            page.confirmButton = LovePlusTexturedButton.CreateArced(root.transform, font, "Password Confirm", "确定",
                Vector2.zero, false, page.Submit);
            AnchorBottom(page.confirmButton.transform, 1);
            page.input.onValueChanged.AddListener(value => page.confirmButton.interactable = value.Length > 0);
            page.resultRoot = NewFullScreen(root.transform, "Password Result");
            page.resultRoot.AddComponent<Image>().color = new Color(0, 0, 0, .12f);
            var resultSafe = NewFullScreen(page.resultRoot.transform, "Password Result Safe Area");
            resultSafe.AddComponent<LovePlusSafeArea>();
            page.resultDialog = LovePlusInformationDialog.Create(resultSafe.transform, font, "Password Result Dialog", Vector2.zero);
            page.Hide();
            return page;
        }

        public void Show()
        {
            input.text = string.Empty;
            confirmButton.interactable = false;
            resultRoot.SetActive(false);
            closeAfterResult = false;
            gameObject.SetActive(true);
        }

        public void Hide()
        {
            input.DeactivateInputField();
            resultRoot.SetActive(false);
            gameObject.SetActive(false);
        }

        public void Back()
        {
            if (resultRoot.activeSelf)
            {
                DismissResult();
                return;
            }
            ClosePage();
        }

        private void Submit()
        {
            if (resultRoot.activeSelf || input.text.Length == 0) return;
            input.DeactivateInputField();
            try
            {
                var result = redeem(input.text);
                switch (result.Status)
                {
                    case LovePlusPasswordStatus.Success:
                        // Native dialog group 0x2b, entries 8..12. Money is
                        // classified before the generic (girl-independent) gift.
                        var girl = result.Girl == 0 ? "爱花" : result.Girl == 1 ? "凛子" : result.Girl == 2 ? "宁宁" : "女朋友";
                        ShowResult("B O N U S !", result.RewardKind == LovePlusPasswordRewardKind.Money
                            ? "密码已确认。\n获得了 LP币（リッチ）奖励\n「100 LP币」！\n可在恋人篇中使用。"
                            : "已确认密码。\n已获得送给" + girl + "的礼物。", closePage: true);
                        break;
                    case LovePlusPasswordStatus.Duplicate:
                        // Native ordinary duplicate uses entry 7; FEC uses 6.
                        ShowResult("I N F O R M A T I O N", result.ClaimIndex == 27
                            ? "已确认密码。此礼物\n已经获得。" : "此密码已认证。");
                        break;
                    case LovePlusPasswordStatus.LegacyRequiresUi:
                        ShowResult("I N F O R M A T I O N", "这是关联密码，关联功能尚未开放。");
                        break;
                    default:
                        ShowResult("E R R O R", "密码错误。请重新输入。");
                        break;
                }
            }
            catch (Exception error) when (error is System.IO.IOException || error is UnauthorizedAccessException || error is FormatException)
            {
                Debug.LogWarning("LOVEPLUS_PASSWORD_SAVE_FAILED: " + error.Message);
                ShowResult("E R R O R", "兑换记录保存失败。\n请重试。");
            }
        }

        private void ShowResult(string title, string message, bool closePage = false)
        {
            closeAfterResult = closePage;
            resultDialog.TitleLabel.text = title;
            resultDialog.ShowAcknowledgement(message, DismissResult);
            resultRoot.SetActive(true);
        }

        private void DismissResult()
        {
            resultRoot.SetActive(false);
            if (!closeAfterResult) return;
            ClosePage();
        }

        private void ClosePage()
        {
            if (TryPageTransition?.Invoke(ClosePage) == true) return;
            Hide();
            closed?.Invoke();
        }

        private void OnDisable() => input?.DeactivateInputField();

        private static GameObject NewFullScreen(Transform parent, string name)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return rect.gameObject;
        }

        private static void AnchorBottom(Transform value, float x)
        {
            var rect = (RectTransform)value;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(x, 0);
            rect.anchoredPosition = Vector2.zero;
        }
    }
}
