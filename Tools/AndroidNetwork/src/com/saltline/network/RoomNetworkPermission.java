package com.saltline.network;

import android.app.Activity;
import android.content.Intent;
import android.net.VpnService;
import android.os.Bundle;

public final class RoomNetworkPermission extends Activity {
    private static final int PERMISSION = 7641;
    private int request;

    @Override public void onCreate(Bundle saved) {
        super.onCreate(saved);
        request = getIntent().getIntExtra("generation", -1);
        if (!RoomNetwork.current(request)) { finish(); return; }
        if (saved != null) return;
        Intent permission = VpnService.prepare(this);
        if (permission == null) complete();
        else startActivityForResult(permission, PERMISSION);
    }

    @Override protected void onActivityResult(int code, int result, Intent data) {
        super.onActivityResult(code, result, data);
        if (code != PERMISSION) return;
        if (result == RESULT_OK) complete();
        else {
            RoomNetwork.fail(request, "联机连接授权已取消");
            finish();
        }
    }

    private void complete() {
        RoomNetwork.launch(this, request, getIntent().getStringExtra("config"),
            getIntent().getStringExtra("address"));
        finish();
    }
}
