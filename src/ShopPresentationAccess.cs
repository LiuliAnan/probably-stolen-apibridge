using System;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace APIbridge
{
    // The official UI API creates new windows; it does not restore the native
    // OPEN-save presentation. These fixed REV13 members perform display only.
    internal static class ShopPresentationAccess
    {
        private static readonly FieldInfo Closed = typeof(StoreShutterButton).GetField("isClosed", BindingFlags.NonPublic | BindingFlags.Instance);
        private static JObject State(ItemSurface items)
        {
            var s = PlayerStore.Instance; var e = EmporiumEntry.Instance;
            var all = items.StoredItems.Select(p => p.Key).Concat(e.frontInvinvElement.childItems)
                .Concat(e.backInvinvElement.childItems).Distinct().ToArray();
            return new JObject { ["cash"] = s.GetCash(), ["day"] = StoreStation.Instance.dayCounter,
                ["store_state"] = (int)s.storeState,
                ["customer_id"] = s.currentClientInstance == null ? null : "customer:" + s.currentClientInstance.GetHashCode(),
                ["queue_count"] = s.storeClientManager.clientStack.Count,
                ["items"] = new JArray(all.OrderBy(i => items.Identity(i), StringComparer.Ordinal).Select(i => new JObject {
                    ["item_id"] = items.Identity(i), ["count"] = i.unitCount,
                    ["container_id"] = i.parentInventory == null ? null : items.ContainerIdentity(i.parentInventory) })) };
        }
        internal static Func<JObject> Recover(ItemSurface items)
        {
            var s = PlayerStore.Instance; var e = EmporiumEntry.Instance; var door = StoreShutterButton.Instance;
            if (s.playerLocation != PlayerStore.PlayerLocation.IN_STORE || s.storeState != PlayerStore.StoreState.OPEN ||
                s.lockAllFlag > 0 || s.lockAllInventoryFlag > 0 || s.lockShutterButtonFlag > 0 || s.lockNextBellFlag > 0 ||
                s.cinematicMode || s.isClientBeingArrested || s.isHandlingShootout || Interactable.isPaused ||
                DialogUIManager.Instance.isConversationActiveFlag > 0 || NegociationUIManager.IsTradeLocked())
                throw new InvalidOperationException("open_shop_without_transition_or_story_lock_required");
            if (door == null || Closed == null || door.shutterGameObject == null || door.blockerGameObject == null || door.blockerMaskObject == null)
                throw new InvalidOperationException("native_shop_presentation_unavailable");
            bool closed = (bool)Closed.GetValue(door);
            var target = closed ? door.startPosition : door.endPosition;
            var blocker = closed ? door.blockerStartPosition : door.blockerEndPosition;
            if ((door.shutterGameObject.transform.position - target).sqrMagnitude > .000001f ||
                (door.blockerGameObject.transform.localPosition - blocker).sqrMagnitude > .000001f)
                throw new InvalidOperationException("native_shutter_animation_in_progress");
            var before = State(items);
            bool frontHidden = !e.frontInvWindow.IsVisible(), mask = door.blockerMaskObject.gameObject.activeSelf;
            bool changed = closed || frontHidden || mask;
            if (changed)
            {
                OperationBoundary.Touch();
                if (frontHidden) e.ShowFrontArea();
                if (closed) door.ToggleShutterDoor();
                if (mask) door.blockerMaskObject.gameObject.SetActive(false);
            }
            return () => {
                if ((door.shutterGameObject.transform.position - door.endPosition).sqrMagnitude > .000001f ||
                    (door.blockerGameObject.transform.localPosition - door.blockerEndPosition).sqrMagnitude > .000001f) return null;
                var after = State(items);
                if (!JObject.DeepEquals(before, after)) throw new InvalidOperationException("shop_recovery_world_changed_inspect_before_retry");
                bool verified = e.frontInvWindow.IsVisible() && !(bool)Closed.GetValue(door) && !door.blockerMaskObject.gameObject.activeSelf;
                return new JObject { ["status"] = verified ? "completed" : "outcome_unknown", ["verified"] = verified,
                    ["changed"] = changed, ["front_visible"] = e.frontInvWindow.IsVisible(),
                    ["shutter_closed"] = (bool)Closed.GetValue(door), ["blocker_mask_active"] = door.blockerMaskObject.gameObject.activeSelf,
                    ["before"] = before, ["after"] = after, ["business_reopened"] = false,
                    ["source"] = "fixed_native_ShowFrontArea_ToggleShutterDoor_and_open_animation_mask_completion" };
            };
        }
    }
}
