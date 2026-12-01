using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace VoyageRecorder
{
    /// <summary>
    /// A clickable target on the parchment board page. <see cref="VoyageBoardUI"/> hit-tests page space itself so
    /// hover and click never drift while the boat heels; this component drives the native hover outline.
    /// </summary>
    internal sealed class BoardButton : GoPointerButton
    {
        private static readonly FieldInfo OutlineField = AccessTools.Field(typeof(GoPointerButton), "outline");
        internal Action Clicked;
        internal Func<Rect> Area;

        internal bool Hovered
        {
            set => overrideEnableOutline = value;
        }

        public override void Start()
        {
            var existing = GetComponent("Outline");
            if (existing == null) base.Start();
            else OutlineField?.SetValue(this, existing);
        }

        public override void OnActivate()
        {
            if (!unclickable) Clicked?.Invoke();
        }
    }
}
