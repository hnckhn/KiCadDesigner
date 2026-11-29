# GoodNote Android 앱 (WebView 래퍼)

`goodnote-reader-v2.html` 을 그대로 담은 Android 프로젝트입니다.
PDF.js / pdf-lib 는 앱 안에 포함되어 있어 PDF 열기·주석·노트북은 인터넷 없이 동작합니다.
(번역·OCR·AI 기능만 인터넷 필요)

## ★ GitHub 에서 자동으로 APK 만들기 (PC 에 아무것도 설치하지 않음)
1. GitHub 에서 새 저장소(Repository) 생성 (예: goodnote-android, Private 가능)
2. 이 ZIP 을 풀어서 **폴더 안의 모든 파일(숨김 폴더 `.github` 포함)** 을 저장소에 업로드
   - 웹에서: 저장소 > Add file > Upload files 에 폴더 내용 전체를 끌어다 놓기
   - 또는 git:  `git init && git add -A && git commit -m init && git branch -M main && git remote add origin <저장소주소> && git push -u origin main`
3. 업로드(push)되면 **Actions 탭**에서 "Build Android APK" 가 자동 실행됩니다 (약 3~6분).
   수동 실행: Actions > Build Android APK > Run workflow
4. 완료되면
   - 저장소 오른쪽 **Releases** 의 `GoodNote APK build N` 에서 `GoodNote.apk` 다운로드 (폰 브라우저로 바로 받을 수 있음)
   - 또는 Actions 실행 결과 화면 하단 Artifacts > GoodNote-apk
5. 폰에서 `GoodNote.apk` 실행 → "출처를 알 수 없는 앱 설치" 허용 후 설치

앱 화면(HTML)을 고치면 `app/src/main/assets/index.html` 만 교체해서 다시 push 하면 새 APK 가 자동으로 만들어집니다.
(교체 파일의 PDF.js 주소는 `./lib/pdf.min.mjs`, `./lib/pdf.worker.min.mjs`, pdf-lib 는 `./lib/pdf-lib.esm.min.js`)

## 다른 방법 — Android Studio
Android Studio 로 이 폴더를 열고 Build > Build APK(s) → `app/build/outputs/apk/debug/app-debug.apk`

## 알아둘 점
- 폴더 지정 저장(내 문서 폴더 동기화)은 Android WebView 에서 지원되지 않아 앱 내부 저장소(브라우저 저장)에 저장됩니다.
- 내보내기/다운로드 파일은 기기의 Download 폴더에 저장됩니다.
- 마이크 녹음은 처음 사용할 때 권한을 묻습니다.
- 패키지 이름: com.goodnote.reader / 최소 Android 7.0(API 24)
- 구글 플레이 배포용 릴리스 서명은 별도 키스토어가 필요합니다 (Build > Generate Signed Bundle / APK).
