using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace FocusGuard.Services;

/// <summary>
/// Lightweight hardware-accelerated Microsoft.UI.Composition animations (staggered entrances,
/// spring hover lifts, press feedback, and subtle ambient pulsing) for interactive UI cards.
/// </summary>
public static class UiMotion
{
    public static void AnimateEntrance(IReadOnlyList<UIElement> elements, int staggerMs = 55)
    {
        for (var i = 0; i < elements.Count; i++)
        {
            var element = elements[i];
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var compositor = visual.Compositor;

            var delay = TimeSpan.FromMilliseconds(i * staggerMs);
            var easing = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.16f, 1.0f),
                new Vector2(0.30f, 1.0f));

            visual.Opacity = 0f;
            visual.Properties.InsertVector3("Translation", new Vector3(0f, 22f, 0f));

            var fadeAnim = compositor.CreateScalarKeyFrameAnimation();
            fadeAnim.InsertKeyFrame(0f, 0f);
            fadeAnim.InsertKeyFrame(1f, 1f, easing);
            fadeAnim.Duration = TimeSpan.FromMilliseconds(360);
            fadeAnim.DelayTime = delay;

            var slideAnim = compositor.CreateVector3KeyFrameAnimation();
            slideAnim.InsertKeyFrame(0f, new Vector3(0f, 22f, 0f));
            slideAnim.InsertKeyFrame(1f, Vector3.Zero, easing);
            slideAnim.Duration = TimeSpan.FromMilliseconds(420);
            slideAnim.DelayTime = delay;

            visual.StartAnimation("Opacity", fadeAnim);
            visual.StartAnimation("Translation", slideAnim);
        }
    }

    public static void AttachInteractiveHover(FrameworkElement element, float hoverScale = 1.015f, float hoverLiftY = -2.5f)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);

        void EnsureCenter(FrameworkElement fe)
        {
            var visual = ElementCompositionPreview.GetElementVisual(fe);
            visual.CenterPoint = new Vector3((float)fe.ActualWidth * 0.5f, (float)fe.ActualHeight * 0.5f, 0f);
        }

        element.SizeChanged += (s, _) =>
        {
            if (s is FrameworkElement fe)
                EnsureCenter(fe);
        };

        element.PointerEntered += (s, _) =>
        {
            if (s is not FrameworkElement fe) return;
            EnsureCenter(fe);
            AnimateScaleAndLift(fe, new Vector3(hoverScale, hoverScale, 1f), new Vector3(0f, hoverLiftY, 0f));
        };

        element.PointerExited += (s, _) =>
        {
            if (s is not FrameworkElement fe) return;
            EnsureCenter(fe);
            AnimateScaleAndLift(fe, Vector3.One, Vector3.Zero);
        };

        element.PointerPressed += (s, _) =>
        {
            if (s is not FrameworkElement fe) return;
            EnsureCenter(fe);
            AnimateScaleAndLift(fe, new Vector3(0.988f, 0.988f, 1f), Vector3.Zero, durationMs: 110);
        };

        element.PointerReleased += (s, _) =>
        {
            if (s is not FrameworkElement fe) return;
            EnsureCenter(fe);
            AnimateScaleAndLift(fe, new Vector3(hoverScale, hoverScale, 1f), new Vector3(0f, hoverLiftY, 0f), durationMs: 160);
        };
    }

    public static void StartPulse(FrameworkElement element, float minScale = 0.88f, float maxScale = 1.18f, int cycleMs = 1500)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.CenterPoint = new Vector3((float)Math.Max(4, element.ActualWidth * 0.5), (float)Math.Max(4, element.ActualHeight * 0.5), 0f);
        var compositor = visual.Compositor;

        var scaleAnim = compositor.CreateVector3KeyFrameAnimation();
        scaleAnim.InsertKeyFrame(0f, new Vector3(minScale, minScale, 1f));
        scaleAnim.InsertKeyFrame(0.5f, new Vector3(maxScale, maxScale, 1f));
        scaleAnim.InsertKeyFrame(1f, new Vector3(minScale, minScale, 1f));
        scaleAnim.Duration = TimeSpan.FromMilliseconds(cycleMs);
        scaleAnim.IterationBehavior = AnimationIterationBehavior.Forever;

        var opacityAnim = compositor.CreateScalarKeyFrameAnimation();
        opacityAnim.InsertKeyFrame(0f, 0.95f);
        opacityAnim.InsertKeyFrame(0.5f, 0.35f);
        opacityAnim.InsertKeyFrame(1f, 0.95f);
        opacityAnim.Duration = TimeSpan.FromMilliseconds(cycleMs);
        opacityAnim.IterationBehavior = AnimationIterationBehavior.Forever;

        visual.StartAnimation("Scale", scaleAnim);
        visual.StartAnimation("Opacity", opacityAnim);
    }

    private static void AnimateScaleAndLift(FrameworkElement element, Vector3 targetScale, Vector3 targetTranslation, int durationMs = 220)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;

        var springScale = compositor.CreateSpringVector3Animation();
        springScale.FinalValue = targetScale;
        springScale.DampingRatio = 0.68f;
        springScale.Period = TimeSpan.FromMilliseconds(durationMs * 0.25);

        var easing = compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f));
        var moveAnim = compositor.CreateVector3KeyFrameAnimation();
        moveAnim.InsertKeyFrame(1f, targetTranslation, easing);
        moveAnim.Duration = TimeSpan.FromMilliseconds(durationMs);

        visual.StartAnimation("Scale", springScale);
        visual.StartAnimation("Translation", moveAnim);
    }
}
