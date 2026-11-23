# SynScanControl

天体観測用アプリケーション。ガイドカメラの映像から ISS を検出し、SynScan 架台を自動で補正（自動センタリング）します。

## システム構成図

![SynScanControl System Architecture](概要.png)

## 機能

- ガイドカメラ（QHY / SVBONY / 模擬）と、SharpCap のウィンドウ（メインカメラ）の取り込み
- 16 ビット（RAW16）の取り込みと、表示のヒストグラムストレッチ（ガイド）
- ISS の検出、SER の録画と再生
- 自動センタリング（SynScan Pro の UDP MoveAxis、または SatelliteTracker のボタン）

## 必要な環境

- Windows 10/11
- Visual Studio 2022 以降（.NET デスクトップ開発と C++ デスクトップ開発）
- .NET Framework 4.7.2 以上

## セットアップ手順

### 1. リポジトリのクローン

```bash
git clone <repository-url>
cd SynScanControl
```

### 2. 各社 SDK（実機で使うとき）

カメラの SDK は**リポジトリに含みません。ビルドにも要りません**（`include/SVBCameraSDK.h` の型だけ使います）。実機で使うときに、次のどちらかで用意します。

- `lib/x64/` に DLL を置く（Git 管理外）: `SVBCameraSDK.dll`（SVBONY）、`qhyccd.dll`（QHY）、`PlayerOneCamera.dll`（Player One）。あればビルド後に出力フォルダへコピーされます（開発用）。
- アプリのセットアップ「2. ガイドカメラ」の「SDK フォルダ追加…」で、SDK のあるフォルダ（SharpCap のインストール先など）を指定する。

### 3. Visual Studio でプロジェクトを開く

```bash
SynScanControl.sln
```

### 4. ビルド

1. ソリューション構成を `Release|x64` に設定
2. `Build > Build Solution` でビルド
3. 実行ファイルが生成されます：
   - `SynScanControl\bin\Release\SynScanControl.exe`
   - `SynScanControl\bin\Release\SVBONYDLL.dll`
   - `lib/x64/` に各社 SDK の DLL があれば、ビルド後イベントで同じフォルダへコピーされます（開発用）。
4. 配布用のフォルダを作るときは `powershell -ExecutionPolicy Bypass -File tools\publish.ps1`（SDK の DLL を除いて `publish\` に集めます）。

機能の詳細と機能追加の手順は [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) と [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) を参照してください。

## プロジェクト構成

```
SynScanControl/
├── SynScanControl/          # メインアプリ（C# WinForms）
├── SVBONY_DLL/              # 映像入力・検出のネイティブ C++ DLL（gc_* API、P/Invoke で呼び出し）
├── docs/                    # 設計・開発ドキュメント
├── include/                 # SVBONY SDK のヘッダー（型だけ）
├── lib/                     # 各社 SDK の DLL（Git 管理外）
├── tools/                   # 試験ツール、publish.ps1
└── SynScanControl.sln       # ソリューションファイル
```

## トラブルシューティング

### ビルド失敗時
- Visual Studio に「.NET デスクトップ開発」と「C++ によるデスクトップ開発」が入っているか確認
- 実行時にカメラが見つからないときは、SDK の DLL（`lib/x64/` または「SDK フォルダ追加…」）を確認
- ソリューション構成が `Release|x64` に設定されているか確認

## ライセンス

このプロジェクトは MIT ライセンスのもとで公開されています。詳細は [LICENSE](LICENSE) ファイルを参照してください。

## 参考資料

- [SVBONY 公式](https://www.svbony.com/)
