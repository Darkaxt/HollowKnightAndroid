package dev.silksong.shell;

import android.app.Activity;
import android.app.Dialog;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.util.Log;
import android.view.Display;
import android.view.InputDevice;
import android.view.MotionEvent;
import android.view.SurfaceHolder;
import android.view.SurfaceView;
import android.view.View;
import android.view.ViewGroup;
import android.view.Window;
import android.view.inspector.WindowInspector;

import java.lang.reflect.Field;
import java.lang.reflect.InvocationHandler;
import java.lang.reflect.InvocationTargetException;
import java.lang.reflect.Method;
import java.lang.reflect.Proxy;
import java.util.ArrayList;
import java.util.List;

// Unity still owns the Presentation and its render surface. We own its touch
// listener and visibility: disabling a Unity camera cannot hide an Android
// window, and filtering uGUI cannot filter Input.anyKeyDown in a cutscene.
final class SecondaryDisplay implements SurfaceHolder.Callback
{
    private static final String TAG = "SilksongDualScreen";
    private final Activity activity;
    private final Handler handler = new Handler(Looper.getMainLooper());
    private final TouchBuffer touches = new TouchBuffer();
    private final View.OnTouchListener touchListener = this::onTouch;
    private final View.OnGenericMotionListener motionListener = this::onGenericMotion;
    private final View.OnLayoutChangeListener layoutListener =
        (view, left, top, right, bottom, oldLeft, oldTop, oldRight, oldBottom) -> updateSurface();
    private boolean enabled;
    private boolean started;
    private boolean destroyed;
    private boolean discardGesture;
    private View root;
    private SurfaceView surface;
    private View guarded;

    // Closing the second window on back crashes any game, so this runs for all
    // of them, including those that never enable the touch monitor below (#98).
    private final Runnable guard = new Runnable()
    {
        @Override public void run()
        {
            if (!started || destroyed) return;
            try
            {
                if (guarded == null || !guarded.isAttachedToWindow())
                {
                    guarded = secondaryWindow();
                    if (guarded != null) configureWindow(guarded);
                }
                handler.postDelayed(this, 250);
            }
            catch (ReflectiveOperationException | RuntimeException e)
            {
                Log.w(TAG, "Cannot guard the secondary window", e);
            }
        }
    };

    private final Runnable monitor = new Runnable()
    {
        @Override public void run()
        {
            if (!enabled || destroyed) return;
            try
            {
                findSurface();
                updateSurface();
                handler.postDelayed(this, 250);
            }
            catch (ReflectiveOperationException | RuntimeException e)
            {
                Log.e(TAG, "Cannot take ownership of the secondary window", e);
                setEnabledOnUiThread(false);
            }
        }
    };

    SecondaryDisplay(Activity activity) { this.activity = activity; }

    void setEnabled(boolean value)
    {
        activity.runOnUiThread(() -> {
            if (!destroyed) setEnabledOnUiThread(value);
        });
    }

    private void setEnabledOnUiThread(boolean value)
    {
        enabled = value;
        handler.removeCallbacks(monitor);
        if (value && started) monitor.run();
        else
        {
            setSurfaceVisible(false);
            touches.setSurface(0, 0, false, null);
        }
    }

    void onStart()
    {
        started = true;
        handler.removeCallbacks(guard);
        guard.run();
        if (enabled) setEnabledOnUiThread(true);
    }

    void onStop()
    {
        started = false;
        handler.removeCallbacks(guard);
        handler.removeCallbacks(monitor);
        // Keep Unity's SurfaceView attached. GONE destroys its BufferQueue, but
        // Unity retains that native window across stop/start and cannot safely
        // reconnect it on resume. Android hides the owning window for us.
        touches.setSurface(0, 0, false, null);
    }

    void onDestroy()
    {
        setEnabledOnUiThread(false);
        destroyed = true;
        handler.removeCallbacks(guard);
        guarded = null;
        if (surface != null)
        {
            surface.getHolder().removeCallback(this);
            surface.removeOnLayoutChangeListener(layoutListener);
        }
        root = null;
        surface = null;
    }

    double[] poll() { return touches.drain(); }

    private void findSurface() throws ReflectiveOperationException
    {
        if (root != null && root.isAttachedToWindow() &&
            surface != null && surface.isAttachedToWindow()) return;

        if (surface != null)
        {
            surface.getHolder().removeCallback(this);
            surface.removeOnLayoutChangeListener(layoutListener);
        }
        root = null;
        surface = null;
        touches.setSurface(0, 0, false, null);

        View window = secondaryWindow();
        if (window == null) return;
        root = window;
        surface = findSurfaceView(window);
        surface.setOnTouchListener(touchListener);
        surface.setOnGenericMotionListener(motionListener);
        surface.addOnLayoutChangeListener(layoutListener);
        surface.getHolder().addCallback(this);
        touches.noteSurfaceChanged();
        discardGesture = false;
        Log.i(TAG, "Captured secondary surface on display " + window.getDisplay().getDisplayId());
        configureWindow(window);
    }

    /** The attached window with a render surface on another display, or null. */
    private View secondaryWindow() throws ReflectiveOperationException
    {
        int mainDisplay = activity.getWindowManager().getDefaultDisplay().getDisplayId();
        for (View candidate : windowViews())
        {
            Display display = candidate.getDisplay();
            if (display != null && display.getDisplayId() != mainDisplay &&
                candidate.isAttachedToWindow() && findSurfaceView(candidate) != null) return candidate;
        }
        return null;
    }

    // The secondary window is Unity's Presentation, a Dialog, so a back
    // gesture on that display cancels it. Unity never recreates it and its
    // Vulkan swapchain then dereferences the dead surface (issue #26).
    //
    // It can also hold key focus: touching it moves focus there, and the AYN
    // Thor's "lock on lower screen" key focus mode keeps it there. Gamepad
    // buttons and sticks then arrive at this window instead of the game's
    // (issue #55), so they are handed on to the game. Making the window
    // non-focusable is not enough: the lower-screen lock then sends them to
    // whatever focusable window is behind it, such as a frontend.
    //
    // There is no public route from a window's views to its Dialog;
    // DecorView.mWindow is an "unsupported" hidden API, which Android still
    // allows for reflection (verified on the Thor, Android 13).
    private void configureWindow(View decor)
    {
        try
        {
            for (Class<?> c = decor.getClass(); c != null && c != View.class; c = c.getSuperclass())
            {
                Field field;
                try { field = c.getDeclaredField("mWindow"); }
                catch (NoSuchFieldException e) { continue; }
                field.setAccessible(true);
                Object found = field.get(decor);
                if (!(found instanceof Window)) break;
                Window window = (Window) found;
                Window.Callback callback = window.getCallback();
                if (InputForwarder.isInstalled(callback)) return;
                if (callback instanceof Dialog)
                {
                    ((Dialog) callback).setCancelable(false);
                    window.setCallback(InputForwarder.wrap(callback, activity));
                    Log.i(TAG, "Secondary window no longer closes on back; its gamepad input goes to the game");
                    return;
                }
                break;
            }
            Log.w(TAG, "Secondary window is not a Dialog; back can still close it");
        }
        catch (ReflectiveOperationException | RuntimeException e)
        {
            Log.w(TAG, "Cannot fully configure the secondary window", e);
        }
    }

    // Wraps the secondary window's callback so key events and controller
    // motion go to the game's activity, exactly as if they had arrived at the
    // game's own window. Everything else, touch included, still goes to the
    // Dialog. A Proxy rather than a class: Window.Callback has over twenty
    // methods and only two of them change.
    static final class InputForwarder implements InvocationHandler
    {
        private final Window.Callback window;
        private final Window.Callback game;

        private InputForwarder(Window.Callback window, Window.Callback game)
        {
            this.window = window;
            this.game = game;
        }

        static Window.Callback wrap(Window.Callback window, Window.Callback game)
        {
            return (Window.Callback) Proxy.newProxyInstance(
                SecondaryDisplay.class.getClassLoader(),
                new Class<?>[] { Window.Callback.class },
                new InputForwarder(window, game));
        }

        static boolean isInstalled(Window.Callback callback)
        {
            return callback != null && Proxy.isProxyClass(callback.getClass()) &&
                Proxy.getInvocationHandler(callback) instanceof InputForwarder;
        }

        @Override public Object invoke(Object proxy, Method method, Object[] args) throws Throwable
        {
            Window.Callback target = window;
            switch (method.getName())
            {
                case "dispatchKeyEvent":
                    target = game;
                    break;
                case "dispatchGenericMotionEvent":
                    // Mouse and touchpad stay with this window; sticks and
                    // triggers are joystick-class sources.
                    if ((((MotionEvent) args[0]).getSource() & InputDevice.SOURCE_CLASS_POINTER) == 0)
                        target = game;
                    break;
            }
            try { return method.invoke(target, args); }
            catch (InvocationTargetException e) { throw e.getCause(); }
        }
    }

    private List<View> windowViews() throws ReflectiveOperationException
    {
        if (Build.VERSION.SDK_INT >= 29) return WindowInspector.getGlobalWindowViews();

        // WindowInspector was added in Q. These read-only accessors also exist
        // on O/P; no Unity-private fields or obfuscated class names are needed.
        Class<?> type = Class.forName("android.view.WindowManagerGlobal");
        Object manager = type.getMethod("getInstance").invoke(null);
        String[] names = (String[]) type.getMethod("getViewRootNames").invoke(manager);
        Method getRoot = type.getMethod("getRootView", String.class);
        List<View> views = new ArrayList<>();
        for (String name : names)
        {
            Object view = getRoot.invoke(manager, name);
            if (view instanceof View) views.add((View) view);
        }
        return views;
    }

    private static SurfaceView findSurfaceView(View view)
    {
        if (view instanceof SurfaceView) return (SurfaceView) view;
        if (view instanceof ViewGroup)
        {
            ViewGroup group = (ViewGroup) view;
            for (int i = 0; i < group.getChildCount(); i++)
            {
                SurfaceView found = findSurfaceView(group.getChildAt(i));
                if (found != null) return found;
            }
        }
        return null;
    }

    private void setSurfaceVisible(boolean visible)
    {
        // SurfaceView owns a separate BufferQueue. Alpha changes compositor
        // visibility without detaching that queue, unlike GONE or INVISIBLE.
        float alpha = visible ? 1f : 0f;
        if (root != null && root.getAlpha() != alpha) root.setAlpha(alpha);
        if (surface != null && surface.getAlpha() != alpha) surface.setAlpha(alpha);
    }

    private void updateSurface()
    {
        if (root == null || surface == null) return;
        boolean visible = enabled && started;
        setSurfaceVisible(visible);
        android.view.Surface nativeSurface = surface.getHolder().getSurface();
        boolean valid = visible && surface.isAttachedToWindow() &&
            nativeSurface != null && nativeSurface.isValid();
        touches.setSurface(surface.getWidth(), surface.getHeight(), valid,
            valid ? nativeSurface : null);
    }

    @Override public void surfaceCreated(SurfaceHolder holder)
    {
        touches.noteSurfaceChanged();
        updateSurface();
    }
    @Override public void surfaceChanged(SurfaceHolder holder, int format, int width, int height)
    {
        updateSurface();
    }
    @Override public void surfaceDestroyed(SurfaceHolder holder)
    {
        touches.noteSurfaceChanged();
        touches.setSurface(0, 0, false, null);
    }

    private boolean onGenericMotion(View view, MotionEvent event)
    {
        if ((event.getSource() & InputDevice.SOURCE_CLASS_POINTER) != 0) return true;
        return activity.onGenericMotionEvent(event);
    }

    private boolean onTouch(View view, MotionEvent event)
    {
        if (!enabled || !started) return true;
        updateSurface();
        int action = event.getActionMasked();
        if (action == MotionEvent.ACTION_DOWN) discardGesture = false;
        if (discardGesture) return true;
        int width = view.getWidth(), height = view.getHeight();
        if (width <= 0 || height <= 0)
        {
            Log.w(TAG, "Cancelled touch on an unmeasured secondary surface");
            touches.reset();
            discardGesture = true;
            return true;
        }

        int first = 0, count = event.getPointerCount(), phase;
        switch (action)
        {
            case MotionEvent.ACTION_DOWN:
            case MotionEvent.ACTION_POINTER_DOWN:
                phase = 0; // Unity TouchPhase.Began
                first = event.getActionIndex();
                count = first + 1;
                break;
            case MotionEvent.ACTION_UP:
            case MotionEvent.ACTION_POINTER_UP:
                phase = 3; // Ended
                first = event.getActionIndex();
                count = first + 1;
                break;
            case MotionEvent.ACTION_MOVE:
                phase = 1; // Moved
                break;
            case MotionEvent.ACTION_CANCEL:
                phase = 4; // Canceled
                break;
            default:
                return true;
        }

        for (int i = first; i < count; i++)
        {
            if (!touches.offer(event.getPointerId(i), phase,
                event.getX(i) / width, event.getY(i) / height, event.getEventTime()))
            {
                Log.w(TAG, "Secondary touch queue overflow; cancelled the gesture");
                discardGesture = true;
                break;
            }
        }
        // Never inject this event into Unity: even a release can become a
        // synthetic mouse event, and the game's raw input bypasses uGUI.
        return true;
    }

    static final class TouchBuffer
    {
        // Keep HEADER = 4 for older ports that validate (Length - 4) % 5:
        // batch[3] is 0 when not ready and surfaceGeneration (>= 1) when ready.
        static final int HEADER = 4, STRIDE = 5, CAPACITY = 256;
        private final double[] pending = new double[STRIDE * CAPACITY];
        private int count, width, height;
        private long generation, surfaceGeneration = 1;
        private Object surfaceToken;
        private boolean ready;

        synchronized void noteSurfaceChanged()
        {
            surfaceGeneration++;
            reset();
        }

        synchronized void setSurface(int w, int h, boolean available, Object token)
        {
            boolean next = available && w > 0 && h > 0;
            Object nextToken = next ? token : null;
            if (width == w && height == h && ready == next && surfaceToken == nextToken) return;
            width = w;
            height = h;
            ready = next;
            surfaceToken = nextToken;
            surfaceGeneration++;
            reset();
        }

        synchronized void reset()
        {
            count = 0;
            generation++;
        }

        synchronized boolean offer(int id, int phase, double x, double y, long time)
        {
            if (!ready) return true;
            if (count == CAPACITY)
            {
                reset();
                return false;
            }
            int at = count++ * STRIDE;
            pending[at] = id;
            pending[at + 1] = phase;
            pending[at + 2] = x;
            pending[at + 3] = y;
            pending[at + 4] = time;
            return true;
        }

        synchronized double[] drain()
        {
            double[] batch = new double[HEADER + count * STRIDE];
            batch[0] = generation;
            batch[1] = width;
            batch[2] = height;
            batch[3] = ready ? surfaceGeneration : 0;
            System.arraycopy(pending, 0, batch, HEADER, count * STRIDE);
            count = 0;
            return batch;
        }
    }
}
