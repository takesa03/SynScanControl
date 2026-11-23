# SynScanControl アーキテクチャ

SynScanControl は、ISS を撮影するときに、ガイドカメラの映像から ISS を検出して架台を自動で補正する（自動センタリング）ためのアプリです。

> 2026-11-23（v1.1.0）で、旧メイン画面（`FormMain`）、ASCOM による架台制御、SVBONY SDK の静的リンク、OpenCV を取り除きました。以前の構成は Git の履歴（`v1.0.0` 以前）にあります。

| 対象 | 接続方法 | 担当コード |
|---|---|---|
| ガイドカメラ（QHY / SVBONY / 模擬） | 自作の C++ DLL `SVBONYDLL.dll` の `gc_*` API。各社の SDK は実行時に探して読み込む（同梱しない） | `SVBONY_DLL/Gc*.cpp`、`SynScanControl/GuideCameraDll.cs` |
| メインカメラ（SharpCap の画面） | SharpCap のウィンドウの切り出し | `SVBONY_DLL/GcWindow.cpp` |
| SynScan 架台 | USB 接続の SynScan Pro の UDP（MoveAxis のみ）、または SatelliteTracker のボタン | `GuideController.cs`、`AutoCenterSession.cs`、`SatelliteTrackerButtons.cs` |
| SatelliteTracker（外部 Windows アプリ） | Win32 API でウィンドウ内のボタンを探し、マウスメッセージを送る | `SatelliteTracker_util.cs` |

---

## 1. ソリューション構成

```
SynScanControl.sln
├── SVBONY_DLL/            C++ ネイティブ DLL（出力名: SVBONYDLL.dll、x64 のみ）
│   ├── GuideCameraApi.h   映像入力の C API（gc_*）
│   ├── GcCamera.h / GcEngine.cpp   カメラの共通部、取得スレッド、16 ビット、録画
│   ├── GcQhy.cpp / GcSvbony.cpp / GcSim.cpp   カメラごとの実装（SDK は実行時に読み込む）
│   ├── GcWindow.cpp       ウィンドウ取り込み
│   ├── GcSer.cpp          SER の録画と再生
│   ├── GcDetect.cpp       ISS の検出器
│   └── dllmain.cpp / pch.* / framework.h   VS テンプレート
├── SynScanControl/        C# アプリ（.NET Framework 4.7.2、x64。WPF のパネルと WinForms のセットアップ）
│   ├── Program.cs         エントリポイント（パネルを開き、閉じたら後始末して終了）
│   ├── TrackingPanel.cs   ISS 追尾パネル（WPF）
│   ├── FormSetup.cs       セットアップ（1. 架台 / 2. ガイドカメラ / 3. メインカメラ / 4. 校正 / 5. 制御とログ）
│   ├── VideoSetupView.cs  ガイドとメインの映像ページ（右に SharpCap 風の設定パネル）
│   ├── VideoSession.cs    映像源 1 つ分の処理（役割ごとに 1 つ）
│   ├── AutoCenterSetup.cs / AutoCenterSession.cs / GuideController.cs / MountCorrector.cs   自動センタリング
│   ├── SatelliteTrackerButtons.cs / SatelliteTracker_util.cs   SatelliteTracker のボタン操作
│   ├── GuideCameraDll.cs  gc_* の P/Invoke とラッパー
│   ├── DisplayStretch.cs / FrameConvert.cs / HistogramStretchControl.cs   表示ストレッチ（ガイドのみ）
│   ├── VideoSourceSettings.cs / PanelSettings.cs   設定の保存（%APPDATA%\SynScanControl）
│   ├── DarkTheme.cs / DarkArrowPainter.cs / SetupDialogs.cs   配色とダイアログ
│   └── AppInfo.cs / AppIcon.ico / revision.txt   バージョンとアイコン
├── include/SVBCameraSDK.h SVBONY SDK のヘッダー（型と定数だけ。ライブラリは使わない）
├── lib/x64                各社 SDK の DLL（Git 管理外。開発用に Release へコピーされる）
├── docs/                  設計・開発ドキュメント
└── tools/                 試験ツール（.NET 8、sln 外）、publish.ps1、make_icon.py
```

- `SynScanControl` は `SVBONY_DLL` にビルド依存しています。
- `SVBONYDLL.dll` は `SynScanControl\bin\$(Configuration)\` に出力されます。
- C# から C++ への呼び出しは `[DllImport("SVBONYDLL.dll")]` だけで、C++/CLI は使っていません。
- 各社 SDK（`SVBCameraSDK.dll`、`qhyccd.dll`、`PlayerOneCamera.dll`）は **DLL に静的リンクしていません。** 使うカメラのときだけ `LoadLibrary` と `GetProcAddress` で読み込みます（無くてもアプリは起動します）。
  - 開発時は、`lib\x64` にあれば、ビルド後イベントが出力フォルダへコピーします。
  - 発行（`tools\publish.ps1`）では除外します。利用者が SDK を自分で入れます（SharpCap 同梱の `qhyccd.dll` など。「SDK フォルダ追加…」で指定）。
- OpenCV は使いません（検出器は自前です）。

---

## 2. 画面

- **ISS 追尾パネル**（運用の画面）: 自動センタリングの ON/OFF、状態、ガイドとメインのプレビュー、誤差グラフ、手動の方向ボタン。下の「設定…」でセットアップを開く。詳しくは [UI_REDESIGN.md](UI_REDESIGN.md)。
- **セットアップ**: 準備の画面。1. 架台、2. ガイドカメラ、3. メインカメラ、4. 校正、5. 制御とログ。
- ガイドカメラのページ: 右側に折りたたみの設定（露出とゲイン、フレームレート、ROI とビット深度、ヒストグラムストレッチ）。メインカメラのページは SharpCap のウィンドウを切り出すだけなので、露出・ゲイン・ストレッチは出さない。

---

## 3. 処理の流れ

1. 取得スレッド（`GcEngine`）がカメラまたはウィンドウから 1 枚ずつ受け取り、その場で ISS を検出する。
2. 検出結果は `VideoSession` が受け、パネルとセットアップのプレビューに重ねる。ストレッチは表示だけで、検出と録画は生のデータで行う。
3. 自動センタリング（`AutoCenterSession`）が、ガイドとメインの検出位置から架台の補正量を決め、`GuideController` が MoveAxis（または SatelliteTracker のボタン）で送る。
4. 終了の順番は、パネル → セットアップ → 自動補正（OFF、rate 0、切断）→ 映像源 → DLL。

詳細: [GUIDE_CAMERA.md](GUIDE_CAMERA.md)（映像入力）、[ISS_DETECTOR.md](ISS_DETECTOR.md)（検出）、[AUTOCENTER.md](AUTOCENTER.md)（自動センタリング）。

---

## 4. 設定の保存

- `%APPDATA%\SynScanControl\video_sources.txt`: 映像源ごとの設定（ROI、露出、ゲイン、ビット深度 `bits=`、ストレッチ `stretch=`、SDK フォルダ `[sdk]`）。
- パネルの設定（位置、最前面など）: `PanelSettings.cs`。
- 架台・校正の設定: `AutoCenterSession`（[AUTOCENTER.md](AUTOCENTER.md)）。

---

## 5. バージョンとアイコン

- バージョンは `Major.Minor.Build.Revision`。Major.Minor.Build は `SynScanControl.csproj` の `VersionMajorMinorBuild`（現在 1.1.0）、Revision はビルドのたびに `revision.txt` が増える。ウィンドウのタイトルに `v1.1.0.N` と表示。
- リリースは Git のタグ（`v1.0.0` など）。
