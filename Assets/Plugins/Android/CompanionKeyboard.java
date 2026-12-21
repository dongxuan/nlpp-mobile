package dev.loveplus.content;

import android.app.Activity;
import android.graphics.Rect;
import android.os.Build;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.view.WindowInsets;
import android.view.WindowManager;
import android.view.inspector.WindowInspector;
import android.widget.EditText;

// Unity's keyboard area can be empty in fullscreen. Query the actual overlap
// with the game view, in view units, even when rendering below native resolution.
public final class CompanionKeyboard implements Runnable {
    private final Activity activity;
    private final int[] location = new int[2];
    private final Rect visible = new Rect();
    private volatile float overlap = -1;
    private volatile boolean pending;
    private boolean keyboardLocated;

    public CompanionKeyboard(Activity activity) {
        this.activity = activity;
    }

    // Called only while editing. Never block the Unity thread on a UI callback.
    public float sample() {
        if (!pending) {
            pending = true;
            activity.runOnUiThread(this);
        }
        return overlap;
    }

    @Override public void run() {
        try {
            overlap = measure();
            if (Build.VERSION.SDK_INT >= 29 && !keyboardLocated && !activity.hasWindowFocus()) {
                keyboardLocated = passThroughHiddenEditor();
            }
        } catch (RuntimeException unavailable) {
            overlap = -1;
        } finally {
            pending = false;
        }
    }

    // Unity's hidden editor is only one pixel tall, but its bottom dialog may
    // still include the entire cutout inset. Keep its IME focus while letting
    // touches through to the composer. Unity dismisses this dialog on blur.
    private boolean passThroughHiddenEditor() {
        View main = activity.getWindow().getDecorView();
        for (View root : WindowInspector.getGlobalWindowViews()) {
            if (root == main || !root.isAttachedToWindow() || !root.hasWindowFocus() ||
                    root.getDisplay().getDisplayId() != main.getDisplay().getDisplayId() ||
                    !(root.getLayoutParams() instanceof WindowManager.LayoutParams)) continue;
            WindowManager.LayoutParams params = (WindowManager.LayoutParams) root.getLayoutParams();
            if (params.type != WindowManager.LayoutParams.TYPE_APPLICATION ||
                    (params.gravity & Gravity.VERTICAL_GRAVITY_MASK) != Gravity.BOTTOM ||
                    (params.flags & WindowManager.LayoutParams.FLAG_WATCH_OUTSIDE_TOUCH) == 0 ||
                    !hasHiddenEditor(root)) continue;
            if ((params.flags & WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE) == 0) {
                params.flags |= WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE;
                activity.getWindowManager().updateViewLayout(root, params);
            }
            return true;
        }
        return false;
    }

    private static boolean hasHiddenEditor(View view) {
        if (view instanceof EditText)
            return !view.isShown() && view.getLayoutParams().height == 1;
        if (view instanceof ViewGroup) {
            ViewGroup group = (ViewGroup) view;
            for (int i = 0; i < group.getChildCount(); i++)
                if (hasHiddenEditor(group.getChildAt(i))) return true;
        }
        return false;
    }

    private float measure() {
        if (activity.isFinishing() || activity.isDestroyed()) return -1;
        View decor = activity.getWindow().getDecorView();
        View game = decor.findViewById(android.R.id.content);
        if (game == null || !game.isAttachedToWindow() || game.getHeight() <= 0) return -1;
        int height = game.getHeight();
        if (Build.VERSION.SDK_INT >= 30) {
            WindowInsets insets = decor.getRootWindowInsets();
            if (insets != null) {
                int bottom = insets.getInsets(WindowInsets.Type.ime()).bottom;
                if (bottom > 0) {
                    game.getLocationInWindow(location);
                    int covered = location[1] + height - (decor.getHeight() - bottom);
                    // With adjustResize the game can already end at the keyboard.
                    return Math.max(0, Math.min(height, covered)) / (float) height;
                }
            }
        }
        // Older Android versions and IMEs hosted in a separate dialog.
        game.getWindowVisibleDisplayFrame(visible);
        game.getLocationOnScreen(location);
        int covered = location[1] + height - visible.bottom;
        if (visible.isEmpty() || covered <= height / 8 || covered >= height) return -1;
        return covered / (float) height;
    }
}
