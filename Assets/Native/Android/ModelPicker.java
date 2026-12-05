package com.saltline.models;

import android.app.Activity;
import android.app.Fragment;
import android.content.Intent;
import android.net.Uri;
import android.os.Bundle;
import com.unity3d.player.UnityPlayer;
import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.util.UUID;

public final class ModelPicker extends Fragment {
    private static final int REQUEST = 7312;
    private static final int MAX_BYTES = 16 * 1024 * 1024;
    private String destination;

    public static void pick(Activity activity, String folder) {
        activity.runOnUiThread(() -> {
            ModelPicker picker = new ModelPicker();
            Bundle args = new Bundle();
            args.putString("folder", folder);
            picker.setArguments(args);
            activity.getFragmentManager().beginTransaction().add(picker, "SaltLineModelPicker").commit();
        });
    }

    @Override public void onCreate(Bundle saved) {
        super.onCreate(saved);
        destination = getArguments().getString("folder");
        if (saved != null) return;
        Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT);
        intent.addCategory(Intent.CATEGORY_OPENABLE);
        intent.setType("*/*");
        try { startActivityForResult(intent, REQUEST); }
        catch (Exception error) { finish("ERROR:系统文件选择器启动失败"); }
    }

    @Override public void onActivityResult(int request, int result, Intent data) {
        if (request != REQUEST) return;
        if (result != Activity.RESULT_OK || data == null || data.getData() == null) {
            finish("");
            return;
        }
        final Uri uri = data.getData();
        final Activity activity = getActivity();
        new Thread(() -> {
            File output = null;
            try {
                File folder = new File(destination);
                if (!folder.isDirectory() && !folder.mkdirs()) throw new Exception();
                output = new File(folder, "local-" + UUID.randomUUID().toString() + ".glb");
                int total = 0;
                try (InputStream input = activity.getContentResolver().openInputStream(uri);
                     FileOutputStream stream = new FileOutputStream(output)) {
                    if (input == null) throw new Exception();
                    byte[] buffer = new byte[8192];
                    int count;
                    while ((count = input.read(buffer)) != -1) {
                        total += count;
                        if (total > MAX_BYTES) throw new Exception();
                        stream.write(buffer, 0, count);
                    }
                }
                if (total < 20) throw new Exception();
                finish(output.getName());
            } catch (Exception error) {
                if (output != null) output.delete();
                finish("ERROR:请选择不超过16MB的内嵌资源GLB模型");
            }
        }, "SaltLineModelImport").start();
    }

    private void finish(String value) {
        UnityPlayer.UnitySendMessage("DeveloperDiagnostics", "OnModelPicked", value);
        Activity activity = getActivity();
        if (activity != null) activity.runOnUiThread(() -> {
            if (isAdded()) getFragmentManager().beginTransaction().remove(this).commitAllowingStateLoss();
        });
    }
}
