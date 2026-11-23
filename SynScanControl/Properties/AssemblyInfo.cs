using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

// アセンブリに関する一般情報は以下の属性セットをとおして制御されます。
// 制御されます。アセンブリに関連付けられている情報を変更するには、
// これらの属性値を変更します。
[assembly: AssemblyTitle("SynScanControl")]
[assembly: AssemblyDescription("")]
[assembly: AssemblyConfiguration("")]
[assembly: AssemblyCompany("")]
[assembly: AssemblyProduct("SynScanControl")]
[assembly: AssemblyCopyright("Copyright ©  2022 Marumi Takesa")]
[assembly: AssemblyTrademark("")]
[assembly: AssemblyCulture("")]

// ComVisible を false に設定すると、このアセンブリ内の型は COM コンポーネントから
// 参照できなくなります。COM からこのアセンブリ内の型にアクセスする必要がある場合は、
// その型の ComVisible 属性を true に設定してください。
[assembly: ComVisible(false)]

// このプロジェクトが COM に公開される場合、次の GUID が typelib の ID になります
[assembly: Guid("85bf7e8c-e9b0-46a3-afce-d8701db452ac")]

// アセンブリのバージョン情報は、以下の 4 つの値で構成されています:
//
//      メジャー バージョン
//      マイナー バージョン
//      ビルド番号
//      リビジョン
//
// バージョンは SynScanControl.csproj の IncrementRevision がビルドごとに obj\...\VersionInfo.g.cs へ書き出す
// （Major.Minor.Build は csproj の VersionMajorMinorBuild、Revision は revision.txt）。ここには書かない。

// U2: WPF のパネルを開いたときに、プロセスの DPI の扱いを WPF が変えないようにする
// （既存の WinForms 画面は DPI 非対応のまま。変わると開いている画面の大きさが変わる）
[assembly: System.Windows.Media.DisableDpiAwareness]
