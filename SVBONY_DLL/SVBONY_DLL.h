// 以下の ifdef ブロックは、DLL からのエクスポートを容易にするマクロを作成するための
// 一般的な方法です。この DLL 内のすべてのファイルは、コマンド ラインで定義された SVBONYDLL_EXPORTS
// シンボルを使用してコンパイルされます。このシンボルは、この DLL を使用するプロジェクトでは定義できません。
// ソースファイルがこのファイルを含んでいる他のプロジェクトは、
// SVBONYDLL_API 関数を DLL からインポートされたと見なすのに対し、この DLL は、このマクロで定義された
// シンボルをエクスポートされたと見なします。
#ifdef SVBONYDLL_EXPORTS
#define SVBONYDLL_API __declspec(dllexport)
#else
#define SVBONYDLL_API __declspec(dllimport)
#endif

// このクラスは dll からエクスポートされました
class SVBONYDLL_API CSVBONYDLL {
public:
	CSVBONYDLL(void);
	// TODO: メソッドをここに追加します。
};

extern SVBONYDLL_API int nSVBONYDLL;

//SVBONYDLL_API int fnSVBONYDLL(void);

#ifdef  __cplusplus
extern "C" {
#endif	/* __cplusplus */

	struct SVBONYDLL_API SvbonyDllTestData {
		int test1;
		int test2;
		double test3;
	};

	//struct SVBONYDLL_API SvbonyDllData2 {
	//	int width;
	//	int height;
	//	int img[1920 * 1080];
	//	//int img[100 * 100];
	//};

	struct SVBONYDLL_API SvbonyDllParamData {
		int cameraID;
		int width;
		int width_max;
		int height;
		int height_max;
		int gain;
		int gain_min;
		int gain_max;
		long exposure;
		long exposure_min;
		long exposure_max;
	};

	// ここに使用する関数を定義する
	SVBONYDLL_API int fnSVBONYDLL(void);
	SVBONYDLL_API int test(void);
	SVBONYDLL_API int open(void);
	//SVBONYDLL_API int take(void);
	SVBONYDLL_API int take(SvbonyDllTestData* data);
	SVBONYDLL_API int getParams(SvbonyDllParamData* data);
	SVBONYDLL_API int setSize(int w, int h);
	SVBONYDLL_API int setGain(int g);
	SVBONYDLL_API int setExposure(long exposure);
	SVBONYDLL_API void setDetector(int d);
	SVBONYDLL_API int close(void);
	SVBONYDLL_API void whiteBalance(void);

	//SVBONYDLL_API void show(SvbonyDllData2* data);
	//SVBONYDLL_API void show(int* data);

#ifdef  __cplusplus
}		/* extern "C" */
#endif	/* __cplusplus */