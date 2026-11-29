package com.goodnote.reader;

import android.Manifest;
import android.app.Activity;
import android.content.ContentValues;
import android.content.Intent;
import android.content.ContentResolver;
import android.content.UriPermission;
import android.content.pm.PackageManager;
import android.database.Cursor;
import android.os.ParcelFileDescriptor;
import android.provider.DocumentsContract;
import org.json.JSONArray;
import org.json.JSONObject;
import java.io.FileInputStream;
import java.io.ByteArrayOutputStream;
import android.graphics.Color;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Environment;
import android.provider.MediaStore;
import android.util.Base64;
import android.view.View;
import android.view.Window;
import android.webkit.JavascriptInterface;
import android.webkit.MimeTypeMap;
import android.webkit.PermissionRequest;
import android.webkit.ValueCallback;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.Toast;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.util.HashMap;
import java.util.Map;

/**
 * GoodNote (NoteSpace) - 단일 HTML 앱을 WebView 로 감싼 Android 래퍼.
 * 모든 화면 리소스는 assets 에 들어 있고 가상 주소(https://appassets.androidplatform.net/)로 제공되어
 * 인터넷이 없어도 PDF 열기·주석·노트북이 동작합니다. (번역/OCR/AI 기능만 인터넷 필요)
 */
public class MainActivity extends Activity {

    private static final String HOST = "appassets.androidplatform.net";
    private static final String START_URL = "https://" + HOST + "/index.html";
    private static final int REQ_FILE = 1001;
    private static final int REQ_AUDIO = 1002;
    private static final int REQ_TREE = 1003;

    private WebView web;
    private ValueCallback<Uri[]> filePathCallback;
    private PermissionRequest pendingPermission;

    /** blob:/data: 다운로드(앱의 저장·내보내기)를 가로채 기기의 다운로드 폴더에 저장 */
    private static final String DOWNLOAD_HOOK =
            "(function(){if(window.__gnDl)return;window.__gnDl=1;"
            + "function go(a){var h=a.href;fetch(h).then(function(r){return r.blob()}).then(function(b){"
            + "var fr=new FileReader();fr.onloadend=function(){var s=String(fr.result);"
            + "AndroidBridge.saveBase64(a.download||'download',b.type||'application/octet-stream',s.substring(s.indexOf(',')+1))};"
            + "fr.readAsDataURL(b)})}"
            + "function isDl(a){return a&&a.hasAttribute&&a.hasAttribute('download')&&/^(blob:|data:)/.test(a.href)}"
            + "document.addEventListener('click',function(e){var a=e.target.closest&&e.target.closest('a[download]');"
            + "if(isDl(a)){e.preventDefault();e.stopPropagation();go(a)}},true);"
            + "var oc=HTMLAnchorElement.prototype.click;HTMLAnchorElement.prototype.click=function(){"
            + "if(isDl(this)){go(this)}else{oc.call(this)}};})();";

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        Window window = getWindow();
        window.setStatusBarColor(Color.parseColor("#287c61"));

        web = new WebView(this);
        setContentView(web);

        WebSettings s = web.getSettings();
        s.setJavaScriptEnabled(true);
        s.setDomStorageEnabled(true);
        s.setDatabaseEnabled(true);
        s.setAllowFileAccess(false);
        s.setAllowContentAccess(true);
        s.setMediaPlaybackRequiresUserGesture(false);
        s.setSupportZoom(false);
        s.setBuiltInZoomControls(false);
        s.setUseWideViewPort(true);
        s.setLoadWithOverviewMode(true);
        s.setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);

        web.addJavascriptInterface(new Bridge(), "AndroidBridge");

        web.setWebViewClient(new WebViewClient() {
            @Override
            public WebResourceResponse shouldInterceptRequest(WebView view, WebResourceRequest request) {
                Uri uri = request.getUrl();
                if (HOST.equals(uri.getHost())) {
                    return serveAsset(uri);
                }
                return null;
            }

            @Override
            public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
                Uri uri = request.getUrl();
                if (HOST.equals(uri.getHost())) return false;
                try {
                    startActivity(new Intent(Intent.ACTION_VIEW, uri));
                } catch (Exception ignored) {
                }
                return true;
            }

            @Override
            public void onPageFinished(WebView view, String url) {
                view.evaluateJavascript(DOWNLOAD_HOOK, null);
            }
        });

        web.setWebChromeClient(new WebChromeClient() {
            @Override
            public boolean onShowFileChooser(WebView view, ValueCallback<Uri[]> callback,
                                             FileChooserParams params) {
                if (filePathCallback != null) filePathCallback.onReceiveValue(null);
                filePathCallback = callback;
                try {
                    startActivityForResult(params.createIntent(), REQ_FILE);
                } catch (Exception e) {
                    filePathCallback = null;
                    Toast.makeText(MainActivity.this, "파일 선택기를 열 수 없습니다.", Toast.LENGTH_SHORT).show();
                    return false;
                }
                return true;
            }

            @Override
            public void onPermissionRequest(final PermissionRequest request) {
                runOnUiThread(new Runnable() {
                    @Override
                    public void run() {
                        boolean wantsAudio = false;
                        for (String r : request.getResources()) {
                            if (PermissionRequest.RESOURCE_AUDIO_CAPTURE.equals(r)) wantsAudio = true;
                        }
                        if (!wantsAudio) {
                            request.deny();
                            return;
                        }
                        if (Build.VERSION.SDK_INT >= 23
                                && checkSelfPermission(Manifest.permission.RECORD_AUDIO)
                                != PackageManager.PERMISSION_GRANTED) {
                            pendingPermission = request;
                            requestPermissions(new String[]{Manifest.permission.RECORD_AUDIO}, REQ_AUDIO);
                        } else {
                            request.grant(new String[]{PermissionRequest.RESOURCE_AUDIO_CAPTURE});
                        }
                    }
                });
            }
        });

        if (savedInstanceState != null) {
            web.restoreState(savedInstanceState);
        } else {
            web.loadUrl(START_URL);
        }
    }

    /** assets 폴더의 파일을 가상 https 주소로 제공 (ES 모듈·워커·localStorage·보안 컨텍스트 지원) */
    private WebResourceResponse serveAsset(Uri uri) {
        String path = uri.getPath();
        if (path == null || path.equals("/") || path.isEmpty()) path = "/index.html";
        String assetPath = path.substring(1);
        try {
            InputStream in = getAssets().open(assetPath);
            Map<String, String> headers = new HashMap<String, String>();
            headers.put("Cache-Control", "no-cache");
            return new WebResourceResponse(mimeFor(assetPath), "utf-8", 200, "OK", headers, in);
        } catch (IOException e) {
            return new WebResourceResponse("text/plain", "utf-8", 404, "Not Found",
                    new HashMap<String, String>(), new java.io.ByteArrayInputStream(new byte[0]));
        }
    }

    private static String mimeFor(String path) {
        String lower = path.toLowerCase();
        if (lower.endsWith(".html") || lower.endsWith(".htm")) return "text/html";
        if (lower.endsWith(".js") || lower.endsWith(".mjs")) return "text/javascript";
        if (lower.endsWith(".css")) return "text/css";
        if (lower.endsWith(".json")) return "application/json";
        if (lower.endsWith(".wasm")) return "application/wasm";
        String ext = MimeTypeMap.getFileExtensionFromUrl(path);
        String m = ext == null ? null : MimeTypeMap.getSingleton().getMimeTypeFromExtension(ext);
        return m != null ? m : "application/octet-stream";
    }

    /** JS -> Android 파일 저장 브리지 */
    private class Bridge {
        @JavascriptInterface
        public void saveBase64(final String name, final String mime, final String base64) {
            try {
                byte[] data = Base64.decode(base64, Base64.DEFAULT);
                String safeName = (name == null || name.trim().isEmpty()) ? "download" : name.replaceAll("[\\\\/:*?\"<>|]", "_");
                final String where = writeDownload(safeName, mime, data);
                runOnUiThread(new Runnable() {
                    @Override
                    public void run() {
                        Toast.makeText(MainActivity.this, "저장됨: " + where, Toast.LENGTH_LONG).show();
                    }
                });
            } catch (final Exception e) {
                runOnUiThread(new Runnable() {
                    @Override
                    public void run() {
                        Toast.makeText(MainActivity.this, "저장 실패: " + e.getMessage(), Toast.LENGTH_LONG).show();
                    }
                });
            }
        }

        // ===== 저장공간 폴더 선택(SAF) 브리지: JS 의 FileSystemDirectoryHandle 대용 =====
        private final String[] COLS = new String[]{
                DocumentsContract.Document.COLUMN_DOCUMENT_ID,
                DocumentsContract.Document.COLUMN_DISPLAY_NAME,
                DocumentsContract.Document.COLUMN_MIME_TYPE,
                DocumentsContract.Document.COLUMN_SIZE,
                DocumentsContract.Document.COLUMN_LAST_MODIFIED};

        private Uri docUri(String tree, String id) {
            return DocumentsContract.buildDocumentUriUsingTree(Uri.parse(tree), id);
        }

        private JSONObject entryOf(Cursor c) throws Exception {
            JSONObject o = new JSONObject();
            o.put("id", c.getString(0));
            o.put("name", c.getString(1));
            o.put("dir", DocumentsContract.Document.MIME_TYPE_DIR.equals(c.getString(2)));
            o.put("size", c.isNull(3) ? 0 : c.getLong(3));
            o.put("mod", c.isNull(4) ? 0 : c.getLong(4));
            return o;
        }

        private JSONArray listArray(String tree, String id) throws Exception {
            Uri children = DocumentsContract.buildChildDocumentsUriUsingTree(Uri.parse(tree), id);
            JSONArray arr = new JSONArray();
            Cursor c = getContentResolver().query(children, COLS, null, null, null);
            if (c == null) return arr;
            try {
                while (c.moveToNext()) arr.put(entryOf(c));
            } finally {
                c.close();
            }
            return arr;
        }

        private JSONObject findChild(String tree, String parentId, String name) throws Exception {
            JSONArray arr = listArray(tree, parentId);
            for (int i = 0; i < arr.length(); i++) {
                JSONObject o = arr.getJSONObject(i);
                if (name.equals(o.getString("name"))) return o;
            }
            return null;
        }

        private String mimeOf(String name) {
            int dot = name.lastIndexOf('.');
            String ext = dot >= 0 ? name.substring(dot + 1).toLowerCase() : "";
            String m = ext.isEmpty() ? null : MimeTypeMap.getSingleton().getMimeTypeFromExtension(ext);
            return m != null ? m : "application/octet-stream";
        }

        @JavascriptInterface
        public void folderPick() {
            runOnUiThread(new Runnable() {
                @Override
                public void run() {
                    try {
                        Intent i = new Intent(Intent.ACTION_OPEN_DOCUMENT_TREE);
                        i.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION
                                | Intent.FLAG_GRANT_WRITE_URI_PERMISSION
                                | Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION
                                | Intent.FLAG_GRANT_PREFIX_URI_PERMISSION);
                        startActivityForResult(i, REQ_TREE);
                    } catch (Exception e) {
                        sendFolderResult(null);
                        Toast.makeText(MainActivity.this, "폴더 선택기를 열 수 없습니다.", Toast.LENGTH_SHORT).show();
                    }
                }
            });
        }

        @JavascriptInterface
        public boolean folderCan(String tree) {
            try {
                for (UriPermission p : getContentResolver().getPersistedUriPermissions()) {
                    if (p.getUri().toString().equals(tree) && p.isReadPermission() && p.isWritePermission()) return true;
                }
            } catch (Exception ignored) {
            }
            return false;
        }

        @JavascriptInterface
        public String folderList(String tree, String id) {
            try {
                return listArray(tree, id).toString();
            } catch (Exception e) {
                return "ERR:" + e.getMessage();
            }
        }

        @JavascriptInterface
        public String folderChild(String tree, String parentId, String name) {
            try {
                JSONObject o = findChild(tree, parentId, name);
                return o == null ? "" : o.toString();
            } catch (Exception e) {
                return "ERR:" + e.getMessage();
            }
        }

        @JavascriptInterface
        public String folderCreate(String tree, String parentId, String name, boolean dir) {
            try {
                JSONObject o = findChild(tree, parentId, name);
                if (o != null) return o.toString();
                Uri u = DocumentsContract.createDocument(getContentResolver(), docUri(tree, parentId),
                        dir ? DocumentsContract.Document.MIME_TYPE_DIR : mimeOf(name), name);
                if (u == null) return "ERR:만들 수 없습니다: " + name;
                JSONObject r = new JSONObject();
                r.put("id", DocumentsContract.getDocumentId(u));
                r.put("name", name);
                r.put("dir", dir);
                r.put("size", 0);
                r.put("mod", System.currentTimeMillis());
                return r.toString();
            } catch (Exception e) {
                return "ERR:" + e.getMessage();
            }
        }

        @JavascriptInterface
        public String folderInfo(String tree, String id) {
            try {
                Cursor c = getContentResolver().query(docUri(tree, id), COLS, null, null, null);
                if (c == null) return "ERR:not found";
                try {
                    if (!c.moveToFirst()) return "ERR:not found";
                    return entryOf(c).toString();
                } finally {
                    c.close();
                }
            } catch (Exception e) {
                return "ERR:" + e.getMessage();
            }
        }

        @JavascriptInterface
        public String folderDelete(String tree, String id) {
            try {
                DocumentsContract.deleteDocument(getContentResolver(), docUri(tree, id));
                return "ok";
            } catch (Exception e) {
                return "ERR:" + e.getMessage();
            }
        }

        @JavascriptInterface
        public String folderRead(String tree, String id, double offset, int len) {
            try {
                ParcelFileDescriptor pfd = getContentResolver().openFileDescriptor(docUri(tree, id), "r");
                if (pfd == null) return "ERR:열 수 없습니다.";
                FileInputStream in = new FileInputStream(pfd.getFileDescriptor());
                try {
                    in.getChannel().position((long) offset);
                    byte[] buf = new byte[len];
                    int total = 0;
                    while (total < len) {
                        int n = in.read(buf, total, len - total);
                        if (n < 0) break;
                        total += n;
                    }
                    byte[] out = total == len ? buf : java.util.Arrays.copyOf(buf, total);
                    return Base64.encodeToString(out, Base64.NO_WRAP);
                } finally {
                    in.close();
                    pfd.close();
                }
            } catch (Exception e) {
                return "ERR:" + e.getMessage();
            }
        }

        @JavascriptInterface
        public String folderWrite(String tree, String id, String base64, boolean append) {
            try {
                byte[] data = base64 == null || base64.isEmpty() ? new byte[0] : Base64.decode(base64, Base64.DEFAULT);
                OutputStream out = getContentResolver().openOutputStream(docUri(tree, id), append ? "wa" : "wt");
                if (out == null) return "ERR:쓸 수 없습니다.";
                try {
                    out.write(data);
                } finally {
                    out.close();
                }
                return "ok";
            } catch (Exception e) {
                return "ERR:" + e.getMessage();
            }
        }
    }

    private void sendFolderResult(String json) {
        final String js = "window.__gnFolderResult&&window.__gnFolderResult(" + (json == null ? "null" : json) + ")";
        runOnUiThread(new Runnable() {
            @Override
            public void run() {
                if (web != null) web.evaluateJavascript(js, null);
            }
        });
    }

    private String writeDownload(String name, String mime, byte[] data) throws IOException {
        if (Build.VERSION.SDK_INT >= 29) {
            ContentValues v = new ContentValues();
            v.put(MediaStore.Downloads.DISPLAY_NAME, name);
            v.put(MediaStore.Downloads.MIME_TYPE, mime == null || mime.isEmpty() ? "application/octet-stream" : mime);
            v.put(MediaStore.Downloads.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS);
            Uri uri = getContentResolver().insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, v);
            if (uri == null) throw new IOException("다운로드 폴더에 만들 수 없습니다.");
            OutputStream out = getContentResolver().openOutputStream(uri);
            try {
                out.write(data);
            } finally {
                out.close();
            }
            return "Download/" + name;
        } else {
            File dir = getExternalFilesDir(Environment.DIRECTORY_DOWNLOADS);
            if (dir == null) dir = getFilesDir();
            File f = new File(dir, name);
            FileOutputStream out = new FileOutputStream(f);
            try {
                out.write(data);
            } finally {
                out.close();
            }
            return f.getAbsolutePath();
        }
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        if (requestCode == REQ_TREE) {
            if (resultCode == RESULT_OK && data != null && data.getData() != null) {
                try {
                    Uri tree = data.getData();
                    getContentResolver().takePersistableUriPermission(tree,
                            Intent.FLAG_GRANT_READ_URI_PERMISSION | Intent.FLAG_GRANT_WRITE_URI_PERMISSION);
                    String id = DocumentsContract.getTreeDocumentId(tree);
                    String name = id;
                    Cursor c = getContentResolver().query(DocumentsContract.buildDocumentUriUsingTree(tree, id),
                            new String[]{DocumentsContract.Document.COLUMN_DISPLAY_NAME}, null, null, null);
                    if (c != null) {
                        try {
                            if (c.moveToFirst() && c.getString(0) != null) name = c.getString(0);
                        } finally {
                            c.close();
                        }
                    }
                    JSONObject o = new JSONObject();
                    o.put("tree", tree.toString());
                    o.put("id", id);
                    o.put("name", name);
                    sendFolderResult(o.toString());
                } catch (Exception e) {
                    sendFolderResult(null);
                    Toast.makeText(this, "폴더 권한을 저장하지 못했습니다: " + e.getMessage(), Toast.LENGTH_LONG).show();
                }
            } else {
                sendFolderResult(null);
            }
            return;
        }
        if (requestCode == REQ_FILE) {
            if (filePathCallback != null) {
                Uri[] result = null;
                if (resultCode == RESULT_OK && data != null) {
                    if (data.getClipData() != null) {
                        int n = data.getClipData().getItemCount();
                        result = new Uri[n];
                        for (int i = 0; i < n; i++) result[i] = data.getClipData().getItemAt(i).getUri();
                    } else if (data.getData() != null) {
                        result = new Uri[]{data.getData()};
                    }
                }
                filePathCallback.onReceiveValue(result);
                filePathCallback = null;
            }
            return;
        }
        super.onActivityResult(requestCode, resultCode, data);
    }

    @Override
    public void onRequestPermissionsResult(int requestCode, String[] permissions, int[] grantResults) {
        if (requestCode == REQ_AUDIO && pendingPermission != null) {
            if (grantResults.length > 0 && grantResults[0] == PackageManager.PERMISSION_GRANTED) {
                pendingPermission.grant(new String[]{PermissionRequest.RESOURCE_AUDIO_CAPTURE});
            } else {
                pendingPermission.deny();
            }
            pendingPermission = null;
            return;
        }
        super.onRequestPermissionsResult(requestCode, permissions, grantResults);
    }

    @Override
    protected void onSaveInstanceState(Bundle outState) {
        super.onSaveInstanceState(outState);
        if (web != null) web.saveState(outState);
    }

    @Override
    public void onBackPressed() {
        if (web != null && web.canGoBack()) web.goBack();
        else super.onBackPressed();
    }

    @Override
    protected void onPause() {
        super.onPause();
        if (web != null) web.onPause();
    }

    @Override
    protected void onResume() {
        super.onResume();
        if (web != null) web.onResume();
    }

    @Override
    protected void onDestroy() {
        if (web != null) {
            web.destroy();
            web = null;
        }
        super.onDestroy();
    }
}
