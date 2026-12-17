using System;
using LovePlus.Content;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        // The environment outlives every room page. Pages only own controls;
        // changing a menu must not reload, recrop or stop the room underneath.
        private GameObject loverRoomShellRoot;
        private GameObject loverRoomPageHeader;
        private Image loverRoomPageIcon;
        private Image loverRoomPageTitle;
        private Text loverRoomPageCaption;
        private Image loverRoomBackdrop;

        private void EnsureLoverRoomShell(string title = null)
        {
            EnsureRoomEnvironmentCreated();
            loverRoomShellRoot.SetActive(true);
            SetLoverRoomPageTitle(title);
            RefreshRoomBackground();
        }

        private void EnsureRoomEnvironmentCreated()
        {
            if (loverRoomShellRoot != null) return;
            loverRoomShellRoot = CreateRectObject("Lover Room Environment", canvas.transform);
            Stretch((RectTransform)loverRoomShellRoot.transform);
            // Below safe-area controls and all full-screen menu hosts, above
            // scenario artwork. One full-bleed crop is shared by every page.
            loverRoomShellRoot.transform.SetSiblingIndex(safeAreaRoot.GetSiblingIndex());
            loverRoomBackdrop = CreateRoomBackdrop(loverRoomShellRoot.transform);
            var chrome = CreateRectObject("Lover Room Safe Area", loverRoomShellRoot.transform);
            Stretch((RectTransform)chrome.transform);
            chrome.AddComponent<LovePlusSafeArea>();
            loverRoomPageHeader = CreateRectObject("Room Page Header", chrome.transform);
            SetTopStretch((RectTransform)loverRoomPageHeader.transform, LovePlusMyroomHeaderLayout.Height);
            var backing = loverRoomPageHeader.AddComponent<Image>();
            backing.color = Color.white;
            backing.raycastTarget = false;
            LovePlusMyroomHeaderLayout.ExtendAbove(loverRoomPageHeader.transform);
            var pattern = AddImage("Pattern", loverRoomPageHeader.transform,
                "LovePlusDemo/UI/Myroom/common_BG_top240_00", Vector2.zero, new Vector2(240, LovePlusMyroomHeaderLayout.Height));
            pattern.raycastTarget = false;
            pattern.preserveAspect = false;
            pattern.gameObject.AddComponent<LovePlusSpriteFrameAnimation>().Initialize(pattern, new[]
            {
                "LovePlusDemo/UI/Myroom/common_BG_top240_00", "LovePlusDemo/UI/Myroom/common_BG_top240_01",
                "LovePlusDemo/UI/Myroom/common_BG_top240_02", "LovePlusDemo/UI/Myroom/common_BG_top240_03",
                "LovePlusDemo/UI/Myroom/common_BG_top240_04"
            }, 1.5f);
            loverRoomPageIcon = AddImage("Room Page Icon", loverRoomPageHeader.transform,
                "LovePlusDemo/UI/Myroom/common_icon_web_RGBA4", new Vector2(-103, -6), new Vector2(40, 40));
            loverRoomPageIcon.raycastTarget = false;
            loverRoomPageTitle = AddImage("Room Page Title", loverRoomPageHeader.transform,
                "LovePlusDemo/UI/MyroomSubpages/web_toptex_RGBA4", Vector2.zero, new Vector2(140, 16));
            loverRoomPageTitle.raycastTarget = false;
            loverRoomPageCaption = AddText("Scene Caption", loverRoomPageHeader.transform, "", 14, Ink,
                Vector2.zero, new Vector2(170, 20), TextAnchor.MiddleCenter);
            loverRoomPageCaption.raycastTarget = false;
            loverRoomShellRoot.SetActive(false);
        }

        private void SetLoverRoomPageTitle(string title)
        {
            loverRoomPageHeader.SetActive(!string.IsNullOrEmpty(title));
            if (string.IsNullOrEmpty(title)) return;
            var titleKey = title.Replace("　", "").Replace(" ", "");
            var icon = "MYdata";
            switch (titleKey)
            {
                case "日程": icon = "scdule"; break;
                case "邮件": icon = "mail"; break;
                case "电话": icon = "tel"; break;
                case "WEB": icon = "web"; break;
                case "地图": icon = "map"; break;
                case "城市语音设置": icon = "map"; break;
                case "游戏": case "小游戏": icon = "game"; break;
                case "相册": icon = "album"; break;
                case "我的数据": case "物品列表": break;
                case "日历": case "旅行回忆": case "旅行回放": icon = "calender"; break;
                case "选项菜单": case "壁纸设置": case "时间设置": case "声音显示": case "关于": icon = "option"; break;
            }
            loverRoomPageTitle.sprite = null;
            loverRoomPageTitle.gameObject.SetActive(false);
            loverRoomPageCaption.text = titleKey == "日程" ? "日 程" :
                titleKey == "邮件" ? "邮 件" : titleKey == "电话" ? "电 话" :
                titleKey == "地图" ? "地 图" : titleKey == "WEB" ? "WEB" :
                titleKey == "相册" ? "相 册" : titleKey == "游戏" ? "小游戏" : title;
            LovePlusMyroomHeaderLayout.StyleCaption(loverRoomPageCaption);
            loverRoomPageCaption.gameObject.SetActive(true);
            var iconPath = icon == "scdule" || icon == "mail" || icon == "tel"
                ? "main_icon_" + icon + "_RGBA4_NEW" : "common_icon_" + icon + "_RGBA4";
            loverRoomPageIcon.sprite = LovePlusResources.Load<Sprite>("LovePlusDemo/UI/Myroom/" + iconPath);
            loverRoomPageIcon.enabled = loverRoomPageIcon.sprite != null;
            loverRoomPageIcon.preserveAspect = true;
            LovePlusMyroomHeaderLayout.PlaceIcon(loverRoomPageIcon.rectTransform,
                LovePlusMyroomHeaderLayout.IconSize(icon), icon);
        }

        private GameObject CreateLoverRoomPage(string name, string title, Transform parent = null)
        {
            HideLoverHome();
            EnsureLoverRoomShell(title);
            return CreateSolidPanel(name, parent ?? safeAreaRoot, Color.clear);
        }

        private void RestoreLoverRoomMenuAfterOverlay()
        {
            if (loverHomeRoot != null && loverHomeRoot.activeInHierarchy)
                roomMenuTransition.Reset();
        }
    }
}
