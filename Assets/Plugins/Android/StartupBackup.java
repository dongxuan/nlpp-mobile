package dev.loveplus.content;

import android.app.Activity;
import android.app.Fragment;
import android.content.ContentResolver;
import android.content.Intent;
import android.content.SharedPreferences;
import android.database.Cursor;
import android.net.Uri;
import android.os.Bundle;
import android.provider.DocumentsContract;
import android.widget.Toast;
import com.unity3d.player.UnityPlayer;
import org.json.JSONArray;
import org.json.JSONObject;
import java.io.*;
import java.security.MessageDigest;
import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;

public final class StartupBackup extends Fragment {
    private static final int REQUEST = 837;
    private static final int ACCESS = Intent.FLAG_GRANT_READ_URI_PERMISSION | Intent.FLAG_GRANT_WRITE_URI_PERMISSION;
    private static final int[] LIMITS = {5, 10, 30, 50, 100, 0};

    private static SharedPreferences prefs() {
        return UnityPlayer.currentActivity.getSharedPreferences("startup_backup", Activity.MODE_PRIVATE);
    }

    private static String tree() { return prefs().getString("tree", ""); }
    public static boolean enabled() { return prefs().getBoolean("enabled", false) && !tree().isEmpty(); }
    public static int limit() { return prefs().getInt("limit", 30); }
    public static String folder() { return tree().isEmpty() ? "" : DocumentsContract.getTreeDocumentId(Uri.parse(tree())); }
    public static String lastBackup() { return prefs().getString("time:" + tree(), "暂无"); }

    private static void refresh(String receiver, String error) {
        UnityPlayer.UnitySendMessage(receiver, "OnBackupSettingsChanged", error);
    }

    public static void toggle(String receiver) {
        if (tree().isEmpty()) { choose(receiver); return; }
        prefs().edit().putBoolean("enabled", !enabled()).apply();
        refresh(receiver, "");
    }

    public static void cycleLimit(String receiver) {
        int current = limit();
        for (int i = 0; i < LIMITS.length; ++i) {
            if (LIMITS[i] == current) {
                prefs().edit().putInt("limit", LIMITS[(i + 1) % LIMITS.length]).apply();
                break;
            }
        }
        refresh(receiver, "");
    }

    public static void choose(String receiver) {
        Activity activity = UnityPlayer.currentActivity;
        activity.runOnUiThread(() -> {
            try {
                StartupBackup picker = new StartupBackup();
                Bundle args = new Bundle();
                args.putString("receiver", receiver);
                picker.setArguments(args);
                activity.getFragmentManager().beginTransaction().add(picker, "StartupBackup").commitNow();
                picker.startActivityForResult(new Intent(Intent.ACTION_OPEN_DOCUMENT_TREE)
                    .addFlags(ACCESS | Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION |
                        Intent.FLAG_GRANT_PREFIX_URI_PERMISSION), REQUEST);
            } catch (Exception ex) {
                refresh(receiver, "无法打开系统文件夹选择器。");
            }
        });
    }

    @Override public void onActivityResult(int request, int result, Intent data) {
        if (request != REQUEST || getActivity() == null) return;
        String receiver = getArguments().getString("receiver");
        ContentResolver resolver = getActivity().getContentResolver();
        getFragmentManager().beginTransaction().remove(this).commitAllowingStateLoss();
        if (result != Activity.RESULT_OK || data == null) { refresh(receiver, ""); return; }
        try {
            Uri uri = data.getData();
            if (uri == null || !DocumentsContract.isTreeUri(uri) || (data.getFlags() & ACCESS) != ACCESS)
                throw new IOException();
            resolver.takePersistableUriPermission(uri, ACCESS);
            boolean activate = tree().isEmpty() || enabled();
            prefs().edit().putString("tree", uri.toString()).putBoolean("enabled", activate).apply();
            refresh(receiver, "");
        } catch (Exception ex) {
            refresh(receiver, "请重新选择允许长期读写的文件夹。");
        }
    }

    public static void failed() {
        warn("启动备份失败，请检查存档、文件夹授权和剩余空间。");
    }

    private static void warn(String message) {
        Activity activity = UnityPlayer.currentActivity;
        if (activity != null)
            activity.runOnUiThread(() -> Toast.makeText(activity, message, Toast.LENGTH_LONG).show());
    }

    private static String digest(InputStream source, OutputStream target) throws Exception {
        if (source == null) throw new IOException();
        MessageDigest sha = MessageDigest.getInstance("SHA-256");
        try (InputStream input = source) {
            byte[] buffer = new byte[65536];
            int n;
            long total = 0;
            while ((n = input.read(buffer)) != -1) {
                if ((total += n) > 1056L * 1024 * 1024) throw new IOException();
                sha.update(buffer, 0, n);
                if (target != null) target.write(buffer, 0, n);
            }
        }
        return android.util.Base64.encodeToString(sha.digest(), android.util.Base64.NO_WRAP);
    }

    private static String displayName(ContentResolver resolver, Uri uri) throws IOException {
        String column = DocumentsContract.Document.COLUMN_DISPLAY_NAME;
        try (Cursor cursor = resolver.query(uri, new String[]{column}, null, null, null)) {
            if (cursor == null) throw new IOException();
            if (!cursor.moveToFirst()) throw new FileNotFoundException();
            return cursor.getString(0);
        }
    }

    // Never discover deletion candidates by scanning the user's directory.
    private static boolean matches(ContentResolver resolver, JSONObject entry) throws Exception {
        Uri uri = Uri.parse(entry.getString("uri"));
        if (!entry.getString("name").equals(displayName(resolver, uri))) return false;
        return entry.getString("hash").equals(digest(resolver.openInputStream(uri), null));
    }

    public static void publish(String path, String fingerprint) {
        File archive = new File(path);
        String directory = tree();
        int keep = limit();
        SharedPreferences settings = prefs();
        ContentResolver resolver = UnityPlayer.currentActivity.getContentResolver();
        new Thread(() -> {
            try {
                save(resolver, settings, directory, archive, fingerprint, keep);
            } catch (Exception ex) {
                failed();
            } finally {
                archive.delete();
            }
        }, "StartupBackup").start();
    }

    private static void save(ContentResolver resolver, SharedPreferences settings, String directory,
                             File archive, String fingerprint, int keep) throws Exception {
        String key = "history:" + directory;
        JSONArray history = new JSONArray(settings.getString(key, "[]"));
        if (history.length() > 0) {
            JSONObject last = history.getJSONObject(history.length() - 1);
            if (fingerprint.equals(last.getString("content"))) {
                try {
                    if (matches(resolver, last)) return;
                } catch (FileNotFoundException ignored) { /* Recreate a removed backup. */ }
            }
        }

        Uri tree = Uri.parse(directory);
        Uri parent = DocumentsContract.buildDocumentUriUsingTree(tree, DocumentsContract.getTreeDocumentId(tree));
        Date now = new Date();
        String name = "NLPP_Backup_" + new SimpleDateFormat("yyyy-MM-dd_HH-mm-ss", Locale.ROOT).format(now) + ".zip";
        Uri dest = DocumentsContract.createDocument(resolver, parent, "application/zip", name);
        if (dest == null) throw new IOException();
        String hash;
        try {
            try (OutputStream out = resolver.openOutputStream(dest, "w")) {
                if (out == null) throw new IOException();
                hash = digest(new FileInputStream(archive), out);
            }
            if (!hash.equals(digest(resolver.openInputStream(dest), null))) throw new IOException();
        } catch (Exception ex) {
            DocumentsContract.deleteDocument(resolver, dest);
            throw ex;
        }
        // A provider can reuse a deleted document ID or adjust a duplicate filename.
        for (int i = history.length() - 1; i >= 0; --i)
            if (dest.toString().equals(history.getJSONObject(i).getString("uri"))) history.remove(i);
        name = displayName(resolver, dest);
        history.put(new JSONObject().put("uri", dest.toString()).put("name", name)
            .put("hash", hash).put("content", fingerprint));
        String time = new SimpleDateFormat("yyyy-MM-dd HH:mm:ss", Locale.ROOT).format(now);
        if (!settings.edit().putString(key, history.toString()).putString("time:" + directory, time).commit())
            throw new IOException();

        try {
            while (keep > 0 && history.length() > keep) {
                JSONObject old = history.getJSONObject(0);
                try {
                    if (matches(resolver, old) && !DocumentsContract.deleteDocument(resolver, Uri.parse(old.getString("uri"))))
                        throw new IOException();
                } catch (FileNotFoundException ignored) { /* Already removed. */ }
                history.remove(0);
            }
        } catch (Exception ex) {
            warn("备份已保存，部分旧备份未能清理。");
        } finally {
            settings.edit().putString(key, history.toString()).apply();
        }
    }
}
