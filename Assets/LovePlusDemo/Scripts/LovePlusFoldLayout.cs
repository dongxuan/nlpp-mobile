using System;

namespace LovePlus.Demo
{
    // Pixel coordinates, origin at bottom left. Independent of Unity for desktop tests.
    public struct LovePlusFoldLayout
    {
        public readonly float X, Y, Width, Height, Scale;
        public const float DesignWidth = 240;
        // File selection needs 435 units plus 90 for header and footer.
        public const float MinimumHeight = 525;

        private LovePlusFoldLayout(float left, float bottom, float right, float top)
        {
            Height = top - bottom;
            Scale = Math.Min((right - left) / DesignWidth, Height / MinimumHeight);
            Width = DesignWidth * Scale;
            X = left + (right - left - Width) * 0.5f;
            Y = bottom;
        }

        public static LovePlusFoldLayout Fit(int width, int height,
            float left, float bottom, float right, float top,
            float hingeLeft, float hingeBottom, float hingeRight, float hingeTop)
        {
            if (width <= 0 || height <= 0) return default(LovePlusFoldLayout);
            left = Math.Max(0, left);
            bottom = Math.Max(0, bottom);
            right = Math.Min(width, right);
            top = Math.Min(height, top);
            // Fold transitions can briefly report an empty or out-of-bounds safe area.
            if (!(right > left && top > bottom))
            {
                left = bottom = 0;
                right = width;
                top = height;
            }
            if (hingeRight > hingeLeft && hingeTop > hingeBottom &&
                hingeLeft < right && hingeRight > left && hingeBottom < top && hingeTop > bottom)
            {
                // Use the larger pane. In a tie use the left page or tabletop upper half.
                if (hingeTop - hingeBottom > hingeRight - hingeLeft)
                {
                    if (hingeLeft - left >= right - hingeRight) right = hingeLeft;
                    else left = hingeRight;
                }
                else
                {
                    if (top - hingeTop >= hingeBottom - bottom) bottom = hingeTop;
                    else top = hingeBottom;
                }
            }
            if (right <= left || top <= bottom) return default(LovePlusFoldLayout);
            return new LovePlusFoldLayout(left, bottom, right, top);
        }
    }
}
