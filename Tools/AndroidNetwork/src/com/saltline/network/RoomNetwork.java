package com.saltline.network;

import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.net.VpnService;
import android.os.Build;

public final class RoomNetwork {
    static final String INSTANCE = "saltline-room";
    private static int generation;
    private static volatile String state = "idle";
    private static volatile String error = "";

    private RoomNetwork() {}

    public static synchronized void start(Activity activity, String config, String address) {
        final int request = ++generation;
        state = "permission";
        error = "";
        activity.runOnUiThread(new Runnable() { @Override public void run() {
            if (!current(request)) return;
            try {
                if (VpnService.prepare(activity) == null) {
                    launch(activity, request, config, address);
                } else {
                    Intent intent = new Intent(activity, RoomNetworkPermission.class);
                    intent.putExtra("generation", request);
                    intent.putExtra("config", config);
                    intent.putExtra("address", address);
                    activity.startActivity(intent);
                }
            } catch (RuntimeException failure) {
                fail(request, "无法申请联机连接授权");
            }
        }});
    }

    static synchronized boolean current(int request) { return generation == request; }

    static synchronized void update(int request, String value) {
        if (current(request)) state = value;
    }

    static synchronized void fail(int request, String message) {
        if (!current(request)) return;
        error = message;
        state = "failed";
    }

    static void launch(Context context, int request, String config, String address) {
        if (!current(request)) return;
        update(request, "connecting");
        Intent intent = new Intent(context, RoomVpnService.class);
        intent.putExtra("generation", request);
        intent.putExtra("config", config);
        intent.putExtra("address", address);
        try {
            if (Build.VERSION.SDK_INT >= 26) context.startForegroundService(intent);
            else context.startService(intent);
        } catch (RuntimeException failure) {
            fail(request, "系统未能启动联机连接");
        }
    }

    public static synchronized void stop(Context context) {
        generation++;
        state = "idle";
        error = "";
        context.stopService(new Intent(context, RoomVpnService.class));
    }

    public static String getState() { return state; }
    public static String getError() { return error; }
}
