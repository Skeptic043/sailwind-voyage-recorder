using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace VoyageRecorder
{
    /// <summary>
    /// Shows Voyage Recorder popups through Sailwind's native <see cref="NotificationUi"/> with a longer duration
    /// and a 1.5x parchment scale applied only while a Voyage Recorder notification is visible, restoring the
    /// native scale before any other notification or when hidden.
    /// </summary>
    internal static class VoyageNotification
    {
        private const float DurationSeconds = 5.5f;
        private const float ParchmentScaleMultiplier = 1.5f;

        private static readonly FieldInfo UiField = AccessTools.Field(typeof(NotificationUi), "UI");

        internal static void Show(string message, float duration = DurationSeconds)
        {
            var ui = NotificationUi.instance;
            if (ui == null) return;
            ui.ShowNotification(message, duration);
            GetScaler(ui)?.ApplyScaled();
        }

        internal static void ResetBeforeAnyNotification(NotificationUi ui)
        {
            if (ui == null) return;
            var scaler = ui.GetComponent<NotificationScaler>();
            if (scaler != null) scaler.Restore();
        }

        private static NotificationScaler GetScaler(NotificationUi ui)
        {
            if (ui == null || UiField == null) return null;
            var scaler = ui.GetComponent<NotificationScaler>();
            if (scaler != null) return scaler;
            var root = UiField.GetValue(ui) as GameObject;
            Transform parchment = root?.transform.Find("notification UI");
            if (root == null || parchment == null) return null;
            scaler = ui.gameObject.AddComponent<NotificationScaler>();
            scaler.Init(root, parchment);
            return scaler;
        }

        [HarmonyPatch(typeof(NotificationUi), nameof(NotificationUi.ShowNotification), typeof(string), typeof(float))]
        private static class NotificationResetPatch
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(NotificationUi __instance) => ResetBeforeAnyNotification(__instance);
        }

        private sealed class NotificationScaler : MonoBehaviour
        {
            private GameObject root;
            private Transform parchment;
            private Vector3 nativeScale;
            private bool scaled;
            private bool seenActive;

            internal void Init(GameObject uiRoot, Transform parchmentTransform)
            {
                root = uiRoot;
                parchment = parchmentTransform;
                nativeScale = parchmentTransform.localScale;
            }

            internal void ApplyScaled()
            {
                if (parchment == null) return;
                if (!scaled) nativeScale = parchment.localScale;
                parchment.localScale = new Vector3(
                    nativeScale.x * ParchmentScaleMultiplier,
                    nativeScale.y * ParchmentScaleMultiplier,
                    nativeScale.z);
                scaled = true;
                seenActive = root != null && root.activeInHierarchy;
            }

            internal void Restore()
            {
                if (!scaled || parchment == null) return;
                parchment.localScale = nativeScale;
                scaled = false;
                seenActive = false;
            }

            private void LateUpdate()
            {
                if (!scaled || root == null) return;
                if (root.activeInHierarchy) { seenActive = true; return; }
                if (seenActive) Restore();
            }
        }
    }
}
