// SVBONY_DLL.cpp : DLL 用にエクスポートされる関数を定義します。
//
//Created by M.Takesa 26-Nov-2022

#include "pch.h"
#include "framework.h"
#include "SVBONY_DLL.h"

#include "SVBCameraSDK.h"
#include <assert.h>
#include <chrono>
#include <thread>

#include <windows.h>
#include <stdio.h>

//OpenCV
#include <opencv2/opencv.hpp>
#include <opencv2/core/core.hpp>
#include <opencv2/imgproc/imgproc.hpp>
#include <opencv2/objdetect/objdetect.hpp>
#include <opencv2/features2d/features2d.hpp>
#include <opencv2/highgui/highgui.hpp>
using namespace std;
using namespace cv;

#ifdef _DEBUG
#pragma comment(lib, "opencv_world460d.lib")
#else
#pragma comment(lib, "opencv_world460.lib")
#endif

// これは、エクスポートされた変数の例です
SVBONYDLL_API int nSVBONYDLL=0;

// これは、エクスポートされた関数の例です。
SVBONYDLL_API int fnSVBONYDLL(void)
{
    return 0;
}

/// <summary>
/// テストコード
/// </summary>
/// <param name=""></param>
/// <returns></returns>
SVBONYDLL_API int test(void)
{
    //return 999;
    //int cameraNum = 1;
    int cameraNum = SVBGetNumOfConnectedCameras();
    //AllocConsole();
    printf("Scan camera number: %d\r\n", cameraNum);
    //return cameraNum;
    //return 0;

	SVB_ERROR_CODE ret;
	int cameraID = -1;
	for (int i = 0; i < cameraNum; i++)
	{
		SVB_CAMERA_INFO cameraInfo;
		ret = SVBGetCameraInfo(&cameraInfo, i);
		if (ret == SVB_SUCCESS)
		{
			printf("Friendly name: %s\r\n", cameraInfo.FriendlyName);
			printf("Port type: %s\r\n", cameraInfo.PortType);
			printf("SN: %s\r\n", cameraInfo.CameraSN);
			printf("Device ID: 0x%x\r\n", cameraInfo.DeviceID);
			printf("Camera ID: %d\r\n", cameraInfo.CameraID);
			cameraID = cameraInfo.CameraID;
		}
	}

	if (cameraID == -1)
		return -1;

	//return cameraID;

	//////////////////////////////////////
	// open the camera
	//カメラ開始
	ret = SVBOpenCamera(cameraID);
	if (ret != SVB_SUCCESS)
	{
		printf("open camera failed.\r\n");
		return -1;
	}
	//return ret;

	/////////////////////////////////////
	// get camera's property and print the information.
	// カメラ情報
	SVB_CAMERA_PROPERTY cameraProperty;
	ret = SVBGetCameraProperty(cameraID, &cameraProperty);
	if (ret != SVB_SUCCESS)
	{
		printf("get camera property failed\r\n");
		SVBCloseCamera(cameraID);
		return -1;
	}
	printf("camera maximum width %ld\r\n", cameraProperty.MaxWidth);
	printf("camera maximum height %ld\r\n", cameraProperty.MaxHeight);
	printf("camera color space: %s\r\n", cameraProperty.IsColorCam ? "color" : "mono");
	printf("camera bayer pattern: %d\r\n", cameraProperty.BayerPattern);

	//ビデオフォーマット
	for (int i = 0; i < sizeof(cameraProperty.SupportedVideoFormat) / sizeof(cameraProperty.SupportedVideoFormat[0]); i++)
	{
		printf("support img type: %d\r\n", cameraProperty.SupportedVideoFormat[i]);
		if (cameraProperty.SupportedVideoFormat[i] == SVB_IMG_END)
			break;
	}
	printf("Max depth: %d\r\n", cameraProperty.MaxBitDepth);
	printf("Is trigger camera: %s\r\n", cameraProperty.IsTriggerCam ? "YES" : "NO");

	///////////////////////////////////////////////
	// カメラ制御
	int controlsNum = 0;
	ret = SVBGetNumOfControls(cameraID, &controlsNum);
	assert(ret == SVB_SUCCESS);

	for (int i = 0; i < controlsNum; i++)
	{
		SVB_CONTROL_CAPS caps;
		ret = SVBGetControlCaps(cameraID, i, &caps);
		assert(ret == SVB_SUCCESS);
		//printf("=================================\r\n");
		//printf("control type: %d\r\n", caps.ControlType);
		//printf("control name: %s\r\n", caps.Name);
		//printf("control Description: %s\r\n", caps.Description);
		//printf("Maximum value: %ld\r\n", caps.MaxValue);
		//printf("minimum value: %ld\r\n", caps.MinValue);
		//printf("default value: %ld\r\n", caps.DefaultValue);
		//printf("is auto supported: %s\r\n", caps.IsAutoSupported ? "YES" : "NO");
		//printf("is writable: %s\r\n", caps.IsWritable ? "YES" : "NO");
		//printf(">>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>\r\n");
		long value;
		SVB_BOOL isAuto;
		ret = SVBGetControlValue(cameraID, caps.ControlType, &value, &isAuto);
		assert(ret == SVB_SUCCESS);
		printf("control type %d value %ld\r\n", caps.ControlType, value);
		if (caps.IsWritable)
		{
			if (caps.ControlType == SVB_EXPOSURE)
				isAuto = SVB_FALSE;
			if (caps.ControlType == SVB_GAIN)
				value = 120;
			//value = 1000;
			ret = SVBSetControlValue(cameraID, caps.ControlType, value, isAuto);
			assert(ret == SVB_SUCCESS);
		}
		//printf("<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<\r\n");
	}

	////////////////////////////////////////////
	// ROI
	int startX, startY, width, height, bin;
	int w = 800, h = 600;
	ret = SVBSetROIFormat(cameraID, (cameraProperty.MaxWidth - w) / 2, (cameraProperty.MaxHeight - h) / 2, w, h, 1);
	assert(ret == SVB_SUCCESS);
	ret = SVBGetROIFormat(cameraID, &startX, &startY, &width, &height, &bin);
	assert(ret == SVB_SUCCESS);
	printf("camera ROI, startX %d, startY %d, width %d, height %d, bin %d\r\n", startX, startY
		, width, height, bin);

	// ホワイトバランス
	long value;
	SVB_BOOL bAuto;
	ret = SVBGetControlValue(cameraID, SVB_WB_R, &value, &bAuto);
	printf("WB_R bAuto %d, value %ld\n", bAuto, value);
	ret = SVBGetControlValue(cameraID, SVB_WB_G, &value, &bAuto);
	printf("WB_G bAuto %d, value %ld\n", bAuto, value);
	ret = SVBGetControlValue(cameraID, SVB_WB_B, &value, &bAuto);
	printf("WB_B bAuto %d, value %ld\n", bAuto, value);

	//////////////////////////////////////////////////
	// ピクセルサイズ
	float pixelSize;
	ret = SVBGetSensorPixelSize(cameraID, &pixelSize);
	if (ret == SVB_SUCCESS)
		printf("sensor pixel size %f\r\n", pixelSize);
	else if (ret == SVB_ERROR_UNKNOW_SENSOR_TYPE)
		printf("unknow sensor type\r\n");
	else if (ret == SVB_ERROR_INVALID_ID)
		printf("invalid camera id\r\n");
	else
		printf("other error\r\n");

	//////////////////////////////////////////////////////////////////
	//// カメラモード
	//SVB_CAMERA_MODE cameraMode;
	//ret = SVBGetCameraMode(cameraID, &cameraMode);
	//assert(ret == SVB_SUCCESS);
	//printf("cameraMode: %d\r\n", cameraMode);
	//ret = SVBSetCameraMode(cameraID, SVB_MODE_NORMAL);
	//assert(ret == SVB_SUCCESS);

	////////////////////////////////////////////////////////////////
	// イメージタイプ 
	ret = SVBSetOutputImageType(cameraID, SVB_IMG_RAW8);
	assert(ret == SVB_SUCCESS);
	//return ret;

	//パラメータ自動保存
	SVBSetAutoSaveParam(cameraID, SVB_TRUE);

	// start video capture
	// キャプチャ開始
	ret = SVBStartVideoCapture(cameraID);
	assert(ret == SVB_SUCCESS);

	/////////////////////////////////////////////////////////////
	int bufferSize = (cameraProperty.MaxBitDepth + 7) / 8 * width * height * 4;
	unsigned char* pBuffer = new unsigned char[bufferSize];
	int captureNum = 0;
	cv::Mat color_img;
	while (true)
	{
		ret = SVBGetVideoData(cameraID, pBuffer, bufferSize, 100);
		if (ret != SVB_SUCCESS)
			continue;
		//char path[256];
		const char* windowName = "SV305";
		cv::Mat gray_img = cv::Mat(height, width, CV_8UC1);
		for (int j = 0; j < (width * height); j++) {
			gray_img.data[j] = (int)pBuffer[j];
		}
		cv::cvtColor(gray_img, color_img, cv::COLOR_BayerGB2BGR);
		cv::imshow(windowName, color_img);
		break;//whileループから抜ける．
	}

	//cv::pollKey();
	int key = cv::waitKey(0);
	//if (key == 113)//qボタンが押されたとき
	//{
	//	break;//whileループから抜ける．
	//}
	/////////////////////////////////////////////////////////////
	// stop video capture
	printf("stop camera capture\r\n");
	ret = SVBStopVideoCapture(cameraID);
	assert(ret == SVB_SUCCESS);

	printf("close camera\r\n");
	ret = SVBCloseCamera(cameraID);
	assert(ret == SVB_SUCCESS);

	return ret;
}

int cameraID = -1;
SVB_ERROR_CODE ret;
SVB_CAMERA_PROPERTY cameraProperty;
int width, height;
int gain;
long exposure;
int detectorIndex=0;
bool isChangeSize = false;
bool isOpen = false;
/// <summary>
/// カメラ接続開始
/// </summary>
/// <param name=""></param>
/// <returns></returns>
SVBONYDLL_API int open(void)
{
	if (!isOpen) {
		try {

			int cameraNum = SVBGetNumOfConnectedCameras();
			printf("Scan camera number: %d\n", cameraNum);

			cameraID = -1;
			for (int i = 0; i < cameraNum; i++)
			{
				SVB_CAMERA_INFO cameraInfo;
				ret = SVBGetCameraInfo(&cameraInfo, i);
				if (ret == SVB_SUCCESS)
				{
					printf("Friendly name: %s\n", cameraInfo.FriendlyName);
					printf("Port type: %s\n", cameraInfo.PortType);
					printf("SN: %s\n", cameraInfo.CameraSN);
					printf("Device ID: 0x%x\n", cameraInfo.DeviceID);
					printf("Camera ID: %d\n", cameraInfo.CameraID);
					cameraID = cameraInfo.CameraID;
				}
			}

			if (cameraID == -1)
				throw new std::exception("cameraID Error");
				//return -1;

			//return cameraID;

			//////////////////////////////////////
			// open the camera
			//カメラ開始
			ret = SVBOpenCamera(cameraID);
			if (ret != SVB_SUCCESS)
			{
				printf("open camera failed.\n");
				throw new std::exception("open camera failed");
				//return -1;
			}
			//return ret;

			/////////////////////////////////////
			// get camera's property and print the information.
			// カメラ情報
			//SVB_CAMERA_PROPERTY cameraProperty;
			ret = SVBGetCameraProperty(cameraID, &cameraProperty);
			if (ret != SVB_SUCCESS)
			{
				printf("get camera property failed\n");
				SVBCloseCamera(cameraID);
				throw new std::exception("get camera property failed");
				//return -1;
			}
			printf("camera maximum width %ld\n", cameraProperty.MaxWidth);
			printf("camera maximum height %ld\n", cameraProperty.MaxHeight);
			printf("camera color space: %s\n", cameraProperty.IsColorCam ? "color" : "mono");
			printf("camera bayer pattern: %d\n", cameraProperty.BayerPattern);

			//ビデオフォーマット
			for (int i = 0; i < sizeof(cameraProperty.SupportedVideoFormat) / sizeof(cameraProperty.SupportedVideoFormat[0]); i++)
			{
				printf("support img type: %d\n", cameraProperty.SupportedVideoFormat[i]);
				if (cameraProperty.SupportedVideoFormat[i] == SVB_IMG_END)
					break;
			}
			printf("Max depth: %d\n", cameraProperty.MaxBitDepth);
			printf("Is trigger camera: %s\n", cameraProperty.IsTriggerCam ? "YES" : "NO");

			///////////////////////////////////////////////
			// カメラ制御
			int controlsNum = 0;
			ret = SVBGetNumOfControls(cameraID, &controlsNum);
			assert(ret == SVB_SUCCESS);

			for (int i = 0; i < controlsNum; i++)
			{
				SVB_CONTROL_CAPS caps;
				ret = SVBGetControlCaps(cameraID, i, &caps);
				assert(ret == SVB_SUCCESS);
				//printf("=================================\r\n");
				//printf("control type: %d\r\n", caps.ControlType);
				//printf("control name: %s\r\n", caps.Name);
				//printf("control Description: %s\r\n", caps.Description);
				//printf("Maximum value: %ld\r\n", caps.MaxValue);
				//printf("minimum value: %ld\r\n", caps.MinValue);
				//printf("default value: %ld\r\n", caps.DefaultValue);
				//printf("is auto supported: %s\r\n", caps.IsAutoSupported ? "YES" : "NO");
				//printf("is writable: %s\r\n", caps.IsWritable ? "YES" : "NO");
				//printf(">>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>\r\n");
				long value;
				SVB_BOOL isAuto;
				ret = SVBGetControlValue(cameraID, caps.ControlType, &value, &isAuto);
				assert(ret == SVB_SUCCESS);
				printf("control type %d value %ld\n", caps.ControlType, value);
				if (caps.IsWritable)
				{
					if (caps.ControlType == SVB_EXPOSURE)
						isAuto = SVB_FALSE;
					if (caps.ControlType == SVB_GAIN)
						value = 120;
					//value = 1000;
					ret = SVBSetControlValue(cameraID, caps.ControlType, value, isAuto);
					assert(ret == SVB_SUCCESS);
				}
				//printf("<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<\r\n");
			}

			////////////////////////////////////////////
			// ROI
			//int startX, startY, width, height, bin;
			int startX, startY, bin;
			int w = 800, h = 600;
			ret = SVBSetROIFormat(cameraID, (cameraProperty.MaxWidth - w) / 2, (cameraProperty.MaxHeight - h) / 2, w, h, 1);
			assert(ret == SVB_SUCCESS);
			ret = SVBGetROIFormat(cameraID, &startX, &startY, &width, &height, &bin);
			assert(ret == SVB_SUCCESS);
			printf("camera ROI, startX %d, startY %d, width %d, height %d, bin %d\n", startX, startY
				, width, height, bin);

			// ホワイトバランス
			long value;
			SVB_BOOL bAuto;
			ret = SVBGetControlValue(cameraID, SVB_WB_R, &value, &bAuto);
			printf("WB_R bAuto %d, value %ld\n", bAuto, value);
			ret = SVBGetControlValue(cameraID, SVB_WB_G, &value, &bAuto);
			printf("WB_G bAuto %d, value %ld\n", bAuto, value);
			ret = SVBGetControlValue(cameraID, SVB_WB_B, &value, &bAuto);
			printf("WB_B bAuto %d, value %ld\n", bAuto, value);

			//////////////////////////////////////////////////
			// ピクセルサイズ
			float pixelSize;
			ret = SVBGetSensorPixelSize(cameraID, &pixelSize);
			if (ret == SVB_SUCCESS)
				printf("sensor pixel size %f\n", pixelSize);
			else if (ret == SVB_ERROR_UNKNOW_SENSOR_TYPE)
				printf("unknow sensor type\n");
			else if (ret == SVB_ERROR_INVALID_ID)
				printf("invalid camera id\n");
			else
				printf("other error\n");

			//////////////////////////////////////////////////////////////////
			//// カメラモード
			SVB_CAMERA_MODE cameraMode;
			//ret = SVBGetCameraMode(cameraID, &cameraMode);
			//assert(ret == SVB_SUCCESS);
			//printf("cameraMode: %d\r\n", cameraMode);
			//ret = SVBSetCameraMode(cameraID, SVB_MODE_NORMAL);
			//assert(ret == SVB_SUCCESS);
			ret = SVBSetCameraMode(cameraID, SVB_MODE_TRIG_SOFT);
			assert(ret == SVB_SUCCESS);
			printf("set to soft trigger mode\n");
			////////////////////////////////////////////////////////////////
			// イメージタイプ 
			ret = SVBSetOutputImageType(cameraID, SVB_IMG_RAW8);
			assert(ret == SVB_SUCCESS);
			//return ret;

			//パラメータ自動保存
			SVBSetAutoSaveParam(cameraID, SVB_TRUE);

			// start video capture
			// キャプチャ開始
			ret = SVBStartVideoCapture(cameraID);
			assert(ret == SVB_SUCCESS);

			isOpen = true;
		}
		catch (...) {
			ret = SVB_ERROR_GENERAL_ERROR;
		}
	}
	else {
		ret = SVB_ERROR_VIDEO_MODE_ACTIVE;
	}
	return ret;
}

/// <summary>
/// カメラ接続切断
/// </summary>
/// <param name=""></param>
/// <returns></returns>
SVBONYDLL_API int close(void)
{
	if (isOpen) {
		try {
			/////////////////////////////////////////////////////////////
			// stop video capture
			printf("stop camera capture\n");
			ret = SVBStopVideoCapture(cameraID);
			assert(ret == SVB_SUCCESS);

			printf("close camera\n");
			ret = SVBCloseCamera(cameraID);
			assert(ret == SVB_SUCCESS);

			cv::destroyAllWindows();

			isOpen = false;
		}
		catch (...) {
			ret = SVB_ERROR_GENERAL_ERROR;
		}
	}
	else {
		ret = SVB_ERROR_CAMERA_CLOSED;
	}
	return ret;
}

/// <summary>
/// ホワイトバランス
/// </summary>
/// <param name=""></param>
SVBONYDLL_API void whiteBalance(void) {
	if (isOpen) {
		try {
			/////////////////////////////////////////////////////////////
			// stop video capture
			printf("White Balance Once\n");
			ret = SVBWhiteBalanceOnce(cameraID);
			assert(ret == SVB_SUCCESS);
		}
		catch (...) {
			ret = SVB_ERROR_GENERAL_ERROR;
		}
	}
	else {
		ret = SVB_ERROR_CAMERA_CLOSED;
	}
}

/// <summary>
/// ヒストグラム表示
/// </summary>
/// <param name="src_img"></param>
void drawHistgram(cv::Mat src_img) {
	try {
		// ヒストグラムを描画する画像割り当て
		const int ch_width = 256, ch_height = 100;
		cv::Mat hist_img(cv::Size(ch_width, ch_height), CV_8UC3, cv::Scalar::all(128));
		cv::Mat hist;
		const int hdims[] = { 256 }; // 次元毎のヒストグラムサイズ
		const float hranges[] = { 0,256 };
		const float* ranges[] = { hranges }; // 次元毎のビンの下限上限
		double max_val = .0;
		// シングルチャンネルのヒストグラム計算
		// 画像（複数可），画像枚数，計算するチャンネル，マスク，ヒストグラム（出力），
		// ヒストグラムの次元，ヒストグラムビンの下限上限
		cv::calcHist(&src_img, 1, 0, cv::Mat(), hist, 1, hdims, ranges);
		// 最大値の計算
		cv::minMaxLoc(hist, 0, &max_val);
		// ヒストグラムのスケーリングと描画
		cv::Scalar color = cv::Scalar::all(255);
		// スケーリング
		hist = hist * (max_val ? ch_height / max_val : 0.);
		for (int j = 0; j < hdims[0]; ++j) {
			int bin_w = cv::saturate_cast<int>((double)ch_width / hdims[0]);
			cv::rectangle(hist_img,
				cv::Point(j * bin_w, hist_img.rows),
				cv::Point((j + 1) * bin_w, hist_img.rows - cv::saturate_cast<int>(hist.at<float>(j))),
				color, -1);
		}
		cv::namedWindow("Histogram", cv::WindowFlags::WINDOW_AUTOSIZE | cv::WindowFlags::WINDOW_FREERATIO);
		cv::imshow("Histogram", hist_img);
		//メモリ開放
		hist.release();
		hist_img.release();
	}
	catch (...) {
		printf("Error drawHistgram\n");
	}

}

int captureNum = 0;
int bufferSize;
unsigned char* pBuffer;
cv::Mat color_img;
cv::Mat color_img_old; //1つ前の無加工画像
cv::Mat color_img_new; //無加工画像保存用
cv::Mat mask_img;

/// <summary>
/// 人を検出する
/// </summary>
void testHog() {
	try {
		cv::Mat gray_img2;
		cv::cvtColor(color_img, gray_img2, cv::COLOR_BGRA2GRAY); //グレースケール
		//人検出
		cv::HOGDescriptor hog;
		hog.setSVMDetector(cv::HOGDescriptor::getDefaultPeopleDetector());
		std::vector<cv::Rect> found;
		// 画像，検出結果，閾値（SVMのhyper-planeとの距離），
		// 探索窓の移動距離（Block移動距離の倍数），
		// 画像外にはみ出た対象を探すためのpadding，
		// 探索窓のスケール変化係数，グルーピング係数
		hog.detectMultiScale(gray_img2, found, 0.2, cv::Size(8, 8), cv::Size(16, 16), 1.05, 2);
		std::vector<cv::Rect>::const_iterator it = found.begin();
		std::cout << "found:" << found.size() << std::endl;
		for (; it != found.end(); ++it) {
			cv::Rect r = *it;
			// 描画に際して，検出矩形を若干小さくする
			r.x += cvRound(r.width * 0.1);
			r.width = cvRound(r.width * 0.8);
			r.y += cvRound(r.height * 0.07);
			r.height = cvRound(r.height * 0.8);
			cv::rectangle(color_img, r.tl(), r.br(), cv::Scalar(0, 255, 0), 3);
		}
		gray_img2.release();
	}
	catch (...) {

	}
}

/// <summary>
/// SimpleBlob検出器に基づく特徴点検出 ←動かない
/// </summary>
void testSimpleBlob() {
	try {
		cv::Mat gray_img2;
		cv::cvtColor(color_img, gray_img2, cv::COLOR_BGRA2GRAY); //グレースケール
		cv::normalize(gray_img2, gray_img2, 0, 255, cv::NORM_MINMAX); //2値化
		std::vector<cv::KeyPoint> keypoints;
		std::vector<cv::KeyPoint>::iterator itk;
		// SimpleBlob 検出器に基づく特徴点検出
		// thresholdStep=20, other params=default
		cv::SimpleBlobDetector::Params params;
		params.thresholdStep = 20;
		//params.minThreshold = 10;
		//params.maxThreshold = 200;
		cv::Scalar color(200, 255, 100);
		cv::SimpleBlobDetector::create(params)
		 ->detect(gray_img2, keypoints);
		for (itk = keypoints.begin(); itk != keypoints.end(); ++itk) {
			cv::circle(color_img, itk->pt, 1, color, -1);
			cv::circle(color_img, itk->pt, itk->size/2, color, 3 , cv::LineTypes::LINE_AA);
		}
		std::cout << "found:" << keypoints.size() << std::endl;

		cv::namedWindow("Check", cv::WindowFlags::WINDOW_AUTOSIZE | cv::WindowFlags::WINDOW_FREERATIO);
		cv::imshow("Check", gray_img2);

		gray_img2.release();
	}
	catch (...) {

	}

}

/// <summary>
/// FAST検出器に基づく特徴点検出
/// </summary>
void testFast() {
	try {
		cv::Mat gray_img2;
		cv::cvtColor(color_img, gray_img2, cv::COLOR_BGRA2GRAY); //グレースケール
		cv::normalize(gray_img2, gray_img2, 0, 255, cv::NORM_MINMAX); //2値化
		std::vector<cv::KeyPoint> keypoints;
		std::vector<cv::KeyPoint>::iterator itk;
		// FAST 検出器に基づく特徴点検出
		  // threashld=70, nonMaxSuppression=true
		//cv::FastFeatureDetector detector(70, false);
		cv::FastFeatureDetector::create(70, false)
			->detect(gray_img2, keypoints);
		cv::Scalar color(100, 255, 100);
		for (itk = keypoints.begin(); itk != keypoints.end(); ++itk) {
			cv::circle(color_img, itk->pt, 1, color, -1);
			cv::circle(color_img, itk->pt, itk->size, color, 1, cv::LineTypes::LINE_AA);
			if (itk->angle >= 0) {
				cv::Point pt2(itk->pt.x + cos(itk->angle) * itk->size, itk->pt.y + sin(itk->angle) * itk->size);
				cv::line(color_img, itk->pt, pt2, color, 1, cv::LineTypes::LINE_AA);
			}
		}
		std::cout << "found:" << keypoints.size() << std::endl;
		
		cv::namedWindow("Check", cv::WindowFlags::WINDOW_AUTOSIZE | cv::WindowFlags::WINDOW_FREERATIO);
		cv::imshow("Check", gray_img2);

		gray_img2.release();
	}
	catch (...) {

	}
}

/// <summary>
/// 固有値に基づく特徴点検出
/// </summary>
void testGoodFeatures(bool harris) {
	try {
		cv::Mat gray_img2;
		cv::cvtColor(color_img, gray_img2, cv::COLOR_BGRA2GRAY); //グレースケール
		cv::normalize(gray_img2, gray_img2, 0, 255, cv::NORM_MINMAX); //2値化
		std::vector<cv::Point2f> corners;
		// 固有値に基づく特徴点検出
		// maxCorners=80, qualityLevel=0.01, minDistance=5, blockSize=3
		// useHarriseDetector=false, K=(0.04)
		//cv::goodFeaturesToTrack(gray_img2, corners, 80, 0.01, 5, cv::Mat(), 3, harris);
		cv::goodFeaturesToTrack(gray_img2, corners, 80, 0.01, 5, mask_img, 3, harris);
		cv::Scalar color(0, 200, 255);
		for (size_t i = 0; i < corners.size(); i++) {
			cv::circle(color_img, corners[i], 10, color, 1, cv::LineTypes::LINE_AA);
		}
		cv::namedWindow("Check", cv::WindowFlags::WINDOW_AUTOSIZE | cv::WindowFlags::WINDOW_FREERATIO);
		cv::imshow("Check", gray_img2);

		gray_img2.release();
	}
	catch (...) {

	}
}

/// <summary>
/// SIFT検出器に基づく特徴点検出
/// </summary>
void testSift() {
	try {
		cv::Mat gray_img2;
		cv::cvtColor(color_img, gray_img2, cv::COLOR_BGRA2GRAY); //グレースケール
		cv::normalize(gray_img2, gray_img2, 0, 255, cv::NORM_MINMAX); //2値化
		std::vector<cv::KeyPoint> keypoints;
		std::vector<cv::KeyPoint>::iterator itk;
		// SIFT 検出器に基づく特徴点検出
		// threshold=0.05, edgeThreshold=10.0
		cv::SiftFeatureDetector::create( 0.05, 10.0)
			->detect(gray_img2, keypoints);
		cv::Scalar color(100, 50, 255);
		for (itk = keypoints.begin(); itk != keypoints.end(); ++itk) {
			cv::circle(color_img, itk->pt, 1, color, -1);
			cv::circle(color_img, itk->pt, itk->size, color, 1, cv::LineTypes::LINE_AA);
			if (itk->angle >= 0) {
				cv::Point pt2(itk->pt.x + cos(itk->angle) * itk->size, itk->pt.y + sin(itk->angle) * itk->size);
				cv::line(color_img, itk->pt, pt2, color, 1, cv::LineTypes::LINE_AA);
			}
		}
		std::cout << "found:" << keypoints.size() << std::endl;

		cv::namedWindow("Check", cv::WindowFlags::WINDOW_AUTOSIZE | cv::WindowFlags::WINDOW_FREERATIO);
		cv::imshow("Check", gray_img2);

		gray_img2.release();
	}
	catch (...) {

	}
}

/// <summary>
/// Lucas-Kanadeメソッド＋画像ピラミッドに基づくオプティカルフロー
/// </summary>
void testPyrLK() {
	try {
		cv::Mat next;
		cv::Mat prev;
		cv::cvtColor(color_img, next, cv::COLOR_BGRA2GRAY); //グレースケール
		cv::cvtColor(color_img_old, prev, cv::COLOR_BGRA2GRAY); //グレースケール
		//cv::normalize(next, next, 0, 255, cv::NORM_MINMAX); //2値化
		//cv::normalize(prev, prev, 0, 255, cv::NORM_MINMAX); //2値化
		cv::threshold(next, next, 70, 255, cv::THRESH_BINARY);
		cv::threshold(prev, prev, 70, 255, cv::THRESH_BINARY);

		std::vector<cv::Point2f> next_pts;
		std::vector<cv::Point2f> prev_pts;

		// 初期化
		cv::Size flowSize(30, 30);
		cv::Point2f center = cv::Point(prev.cols / 2., prev.rows / 2.);
		for (int i = 0; i < flowSize.width; ++i) {
			for (int j = 0; j < flowSize.height; ++j) {
				cv::Point2f p(i * float(prev.cols) / (flowSize.width - 1),
					j * float(prev.rows) / (flowSize.height - 1));
				prev_pts.push_back((p - center) * 0.9f + center);
			}
		}
		// Lucas-Kanadeメソッド＋画像ピラミッドに基づくオプティカルフロー
		// parameters=default
		cv::Mat status, error;
		cv::calcOpticalFlowPyrLK(prev, next, prev_pts, next_pts, status, error);
		// オプティカルフローの表示
		std::vector<cv::Point2f>::const_iterator p = prev_pts.begin();
		std::vector<cv::Point2f>::const_iterator n = next_pts.begin();
		for (; n != next_pts.end(); ++n, ++p) {
			cv::arrowedLine(color_img, *p, *n, cv::Scalar(150, 0, 0), 1,cv::LineTypes::LINE_AA);
		}
		cv::namedWindow("Check", cv::WindowFlags::WINDOW_AUTOSIZE | cv::WindowFlags::WINDOW_FREERATIO);
		cv::imshow("Check", next);
		next.release();
		prev.release();
	}
	catch (...) {

	}
}

/// <summary>
/// 最大オブジェクト抽出
/// </summary>
void testMaxObject() {
	try {
		cv::Mat next;
		cv::Mat prev;
		cv::cvtColor(color_img, next, cv::COLOR_BGRA2GRAY); //グレースケール
		cv::cvtColor(color_img_old, prev, cv::COLOR_BGRA2GRAY); //グレースケール
		//cv::normalize(next, next, 0, 255, cv::NORM_MINMAX); //2値化
		//cv::normalize(prev, prev, 0, 255, cv::NORM_MINMAX); //2値化
		cv::threshold(next, next, 70, 255, cv::THRESH_BINARY);
		cv::threshold(prev, prev, 70, 255, cv::THRESH_BINARY);

		cv::Mat element = cv::Mat::ones(3, 3, CV_8UC1); //3×3の行列で要素はすべて1　dilate処理に必要な行列
		//next = ~next; //色反転
		//prev = ~prev; //色反転
		//cv::dilate(next, next, element, Point(-1, -1), 3);//膨張処理3回 最後の引数で回数を設定
		//cv::dilate(prev, prev, element, Point(-1, -1), 3);//膨張処理3回 最後の引数で回数を設定

		//最大の領域を探す
		//prev
		vector<vector<Point> > contours;
		cv::findContours(prev, contours, cv::RETR_EXTERNAL, cv::CHAIN_APPROX_NONE);
		double max_area = 0;
		int max_area_contour = -1;
		cv::RotatedRect rect;
		//cv::Rect rect;
		for (int j = 0; j < contours.size(); j++) {
			double area = cv::contourArea(contours.at(j));
			if (max_area < area) {
				
				//縦横比をチェック
				rect = cv::minAreaRect(contours.at(j));				
				//rect = cv::boundingRect(contours.at(j));				
				//cv::boxPoints(rect, box);
				if (rect.size.aspectRatio() > 0.5 && rect.size.aspectRatio() < 2) {
				//if ((rect.width/rect.height) > 0.5) {
					max_area = area;
					max_area_contour = j;
				}
			}
		}
		int count = contours.at(max_area_contour).size();
		double x_prev = 0;
		double y_prev = 0;
		for (int k = 0; k < count; k++) {
			x_prev += contours.at(max_area_contour).at(k).x;
			y_prev += contours.at(max_area_contour).at(k).y;
		}
		x_prev /= count;
		y_prev /= count;
		//中心
		circle(color_img, Point(x_prev, y_prev), 40, Scalar(0, 0, 255), 1, cv::LineTypes::LINE_AA);
		//輪郭
		//cv::polylines(color_img, contours.at(max_area_contour), true, Scalar(0, 0, 255), 2, cv::LineTypes::LINE_AA);
		//cv::rectangle(color_img, box.at(0),box.at(1), Scalar(200, 200, 200), 2, cv::LineTypes::LINE_AA);

		//next
		cv::findContours(next, contours, cv::RETR_EXTERNAL, cv::CHAIN_APPROX_NONE);
		max_area = 0;
		max_area_contour = -1;
		for (int j = 0; j < contours.size(); j++) {
			double area = contourArea(contours.at(j));
			if (max_area < area) {
				//縦横比をチェック
				rect = cv::minAreaRect(contours.at(j));
				if (rect.size.aspectRatio() > 0.5 && rect.size.aspectRatio() < 2) {
					max_area = area;
					max_area_contour = j;
				}
			}
		}
		count = contours.at(max_area_contour).size();
		double x_next = 0;
		double y_next = 0;
		for (int k = 0; k < count; k++) {
			x_next += contours.at(max_area_contour).at(k).x;
			y_next += contours.at(max_area_contour).at(k).y;
		}
		x_next /= count;
		y_next /= count;
		//中心
		circle(color_img, Point(x_next, y_next), 50, Scalar(0, 255, 255), 1, cv::LineTypes::LINE_AA);
		//輪郭
		cv::polylines(color_img, contours.at(max_area_contour), true, Scalar(0, 255, 255), 2, cv::LineTypes::LINE_AA);

		//移動量
		cv::arrowedLine(color_img, Point(x_prev, y_prev), Point(x_next, y_next), cv::Scalar(0, 0, 255), 1, cv::LineTypes::LINE_AA,0,0.2);

		cv::namedWindow("Check", cv::WindowFlags::WINDOW_AUTOSIZE | cv::WindowFlags::WINDOW_FREERATIO);
		cv::imshow("Check", next);
		next.release();
		prev.release();
	}
	catch (...) {

	}
}

/// <summary>
/// 撮影
/// </summary>
/// <param name="data"></param>
/// <returns></returns>
/// SVBONYDLL_API void takeAPicture(void* _data)
SVBONYDLL_API int take(SvbonyDllTestData* data)
{
	if (isOpen) {
		try {

			//SvbonyDllData* data = (SvbonyDllData*)_data;
			/////////////////////////////////////////////////////////////
			//if (!pBuffer) {
			if (!pBuffer) {
				bufferSize = (cameraProperty.MaxBitDepth + 7) / 8 * width * height * 4;
				pBuffer = new unsigned char[bufferSize];
			}
			else if (isChangeSize) {
				//サイズ変更時の処理
				delete[] pBuffer;
				bufferSize = (cameraProperty.MaxBitDepth + 7) / 8 * width * height * 4;
				pBuffer = new unsigned char[bufferSize];
				isChangeSize = false;
			}
			//cv::Mat color_img;
			ret = SVB_ERROR_END;
			while (true)
			{
				/////////////////////////////////////////////////////////
				// send a soft trigger signal
				//printf("send a soft trigger %d\n", captureNum++);
				captureNum++;
				std::cout << "send a soft trigger " << captureNum << std::endl;

				ret = SVBSendSoftTrigger(cameraID);
				if (ret != SVB_SUCCESS)
				{
					//printf("send soft trigger failed\n");
					std::cout << "send soft trigger failed" <<  std::endl;
					break;
				}

				ret = SVBGetVideoData(cameraID, pBuffer, bufferSize, 100);
				if (ret != SVB_SUCCESS)
					break;
					//continue;
				const char* windowName = "SV305";
				cv::Mat gray_img = cv::Mat(height, width, CV_8UC1);
				for (int j = 0; j < (width * height); j++) {
					gray_img.data[j] = (int)pBuffer[j];
				}
				if (!color_img_new.empty())
					cv::copyTo(color_img_new, color_img_old, mask_img);
				cv::cvtColor(gray_img, color_img, cv::COLOR_BayerGB2BGR); //デベイヤー

				//無加工画像保存
				cv::copyTo(color_img, color_img_new, mask_img);

				//検出テスト
				switch (detectorIndex) {
				case 1:
					testHog();
					break;
				case 2:
					testSimpleBlob();
					break;
				case 3:
					testFast();
					break;
				case 4:
					testGoodFeatures(false);
					break;
				case 5:
					testGoodFeatures(true);
					break;
				case 6:
					testSift();
					break;
				case 7:
					testPyrLK();
					break;
				case 8:
					testMaxObject();
					break;

				}

				//表示
				cv::imshow(windowName, color_img);

				//ヒストグラム表示
				drawHistgram(gray_img);

				cv::pollKey();
				//int key = cv::waitKey(0);
				//if (key == 113)//qボタンが押されたとき
				//{
				//	break;//whileループから抜ける．
				//}
				//メモリ開放
				gray_img.release();
				//gray_img2.release();
				break;//whileループから抜ける．
			}

			//メモリ開放
			//delete[] pBuffer;
			//color_img.release();
			//return captureNum;
			data->test1 = captureNum;
			//data->test2 = (int)ret;
			data->test2 = gain;
			//data->test3 = ((double)rand()) / 10000.0;
			data->test3 = (double)exposure;
			// 
		}
		catch (...) {
			ret = SVB_ERROR_GENERAL_ERROR;
		}
	}
	else {
		data->test1 = -1;
		data->test2 = -1;
		data->test3 = ((double)-1);
		ret = SVB_ERROR_CAMERA_CLOSED;
	}
	return ret;
}


////SVBONYDLL_API void show(int* data) {
//SVBONYDLL_API void show(SvbonyDllData2* data) {
//
//	try {
//		const char* windowName = "SV305";
//		cv::Mat color_img;
//		cv::Mat gray_img = cv::Mat(data->height, data->width, CV_8UC1);
//		//cv::Mat gray_img = cv::Mat(1080, 1920, CV_8UC1);
//		//for (int j = 0; j < (1920 * 1080); j++) {
//		for (int j = 0; j < (data->width * data->height); j++) {
//				//gray_img.data[j] = (uchar)img[j];
//			//gray_img.data[j * 2] = (data->img[j]);
//			//gray_img.data[j * 2 + 1] = (data->img[j]);
//			//gray_img.data[j * 2] = 100;
//			//gray_img.data[j * 2 + 1] = 50;
//			gray_img.data[j] = data->img[j];
//			//gray_img.data[j] = (uchar)(data[j]);
//			//printf("%d",gray_img.data[j]);
//		}
//		//cv::cvtColor(gray_img, color_img, cv::COLOR_BayerGB2BGR);
//		//color_img = cv::imread("C:\\Users\\takes\\Pictures\\SharpCap Captures\\test\\221002_004835_Jupiter_RC6_QHY.png");
//
//		cv::imshow(windowName, gray_img);
//		//cv::imshow(windowName, color_img);
//		//int key = cv::waitKey(0);
//		cv::pollKey();
//	}
//	catch (...) {
//		printf("error\n");
//	}
//	
//}

SVBONYDLL_API int getParams(SvbonyDllParamData* data) {
	int ret = 0;
	try {
		if (isOpen) {
			data->cameraID = cameraID;
			data->width = width;
			data->height = height;

			try {
				// カメラ情報
				SVB_CAMERA_PROPERTY cameraProperty;
				ret = SVBGetCameraProperty(cameraID, &cameraProperty);
				if (ret != SVB_SUCCESS)
				{
					printf("get camera property failed\n");
					// カメラ情報
					SVB_CAMERA_PROPERTY cameraProperty;
					ret = SVBGetCameraProperty(cameraID, &cameraProperty);
					assert(ret == SVB_SUCCESS);
					if (ret != SVB_SUCCESS)
					{
						printf("get camera property failed\n");
					}
					//printf("camera maximum width %ld\n", cameraProperty.MaxWidth);
					//printf("camera maximum height %ld\n", cameraProperty.MaxHeight);
					data->width_max = cameraProperty.MaxWidth;
					data->height_max = cameraProperty.MaxHeight;
				}

				int controlsNum = 0;
				ret = SVBGetNumOfControls(cameraID, &controlsNum);
				assert(ret == SVB_SUCCESS);

				for (int i = 0; i < controlsNum; i++)
				{
					SVB_CONTROL_CAPS caps;
					ret = SVBGetControlCaps(cameraID, i, &caps);
					assert(ret == SVB_SUCCESS);

					if ((caps.ControlType == SVB_GAIN) || (caps.ControlType == SVB_EXPOSURE)) {

						long value;
						SVB_BOOL isAuto;
						ret = SVBGetControlValue(cameraID, caps.ControlType, &value, &isAuto);
						assert(ret == SVB_SUCCESS);
						//printf("control type %d value %ld\n", caps.ControlType, value);
						//printf("Maximum value: %ld\n", caps.MaxValue);
						//printf("Minimum value: %ld\n", caps.MinValue);
						//printf("default value: %ld\n", caps.DefaultValue);

						if (caps.ControlType == SVB_GAIN) {
							data->gain = (int)value;
							gain = (int)value;
							data->gain_min = (int)caps.MinValue;
							data->gain_max = (int)caps.MaxValue;
						}
						else if (caps.ControlType == SVB_EXPOSURE) {
							data->exposure = value;
							exposure = value;
							data->exposure_min = caps.MinValue;
							data->exposure_max= caps.MaxValue;
						}
						//else {
						//	break;
						//}
					}
				}
			}
			catch (...) {
				printf("getParam Error");
			}

		}
		ret = SVB_SUCCESS;
	}
	catch (...) {
		ret = SVB_ERROR_GENERAL_ERROR;
	}
	return ret;
}

SVBONYDLL_API int setSize(int w,int h) {
	try {
		width = w;
		height = h;

		// ROI
		int startX = (cameraProperty.MaxWidth - width) / 2;
		int startY = (cameraProperty.MaxHeight - height) / 2;
		int bin = 1;
		ret = SVBSetROIFormat(cameraID, startX, startY, width, height, bin);
		assert(ret == SVB_SUCCESS);
		printf("camera ROI, startX %d, startY %d, width %d, height %d, bin %d\r\n", startX, startY
			, width, height, bin);

		isChangeSize = true;
	}
	catch (...) {

	}
	return ret;
}

SVBONYDLL_API int setGain(int g) {
	try {

		int controlsNum = 0;
		ret = SVBGetNumOfControls(cameraID, &controlsNum);
		assert(ret == SVB_SUCCESS);

		for (int i = 0; i < controlsNum; i++)
		{
			SVB_CONTROL_CAPS caps;
			ret = SVBGetControlCaps(cameraID, i, &caps);
			assert(ret == SVB_SUCCESS);

			if (caps.ControlType == SVB_GAIN) {
				long value;
				SVB_BOOL isAuto;
				ret = SVBGetControlValue(cameraID, caps.ControlType, &value, &isAuto);
				assert(ret == SVB_SUCCESS);
				printf("control type %d value %ld\n", caps.ControlType, value);
				printf("Maximum value: %ld\n", caps.MaxValue);
				printf("minimum value: %ld\n", caps.MinValue);
				printf("default value: %ld\n", caps.DefaultValue);

				if (g < (int)caps.MinValue) {
					ret = SVBSetControlValue(cameraID, caps.ControlType, caps.MinValue, SVB_FALSE);
				}
				else if (g > (int)caps.MaxValue) {
					ret = SVBSetControlValue(cameraID, caps.ControlType, caps.MaxValue, SVB_FALSE);
				}
				else {
					ret = SVBSetControlValue(cameraID, caps.ControlType, (long)g, SVB_FALSE);
				}
				assert(ret == SVB_SUCCESS);
				break;
			}
		}
	}
	catch (...) {
		printf("setGain Error");
	}
	return ret;
}

SVBONYDLL_API int setExposure(long exposure) {
	try {

		int controlsNum = 0;
		ret = SVBGetNumOfControls(cameraID, &controlsNum);
		assert(ret == SVB_SUCCESS);

		for (int i = 0; i < controlsNum; i++)
		{
			SVB_CONTROL_CAPS caps;
			ret = SVBGetControlCaps(cameraID, i, &caps);
			assert(ret == SVB_SUCCESS);

			if (caps.ControlType == SVB_EXPOSURE) {
				long value;
				SVB_BOOL isAuto;
				ret = SVBGetControlValue(cameraID, caps.ControlType, &value, &isAuto);
				assert(ret == SVB_SUCCESS);
				printf("control type %d value %ld\n", caps.ControlType, value);
				printf("Maximum value: %ld\n", caps.MaxValue);
				printf("minimum value: %ld\n", caps.MinValue);
				printf("default value: %ld\n", caps.DefaultValue);

				if (exposure < caps.MinValue) {
					ret = SVBSetControlValue(cameraID, caps.ControlType, caps.MinValue, SVB_FALSE);
				}
				else if (exposure > caps.MaxValue) {
					ret = SVBSetControlValue(cameraID, caps.ControlType, caps.MaxValue, SVB_FALSE);
				}
				else {
					ret = SVBSetControlValue(cameraID, caps.ControlType, exposure, SVB_FALSE);
				}
				assert(ret == SVB_SUCCESS);
				break;
			}
		}
	}
	catch (...) {
		printf("setExposure Error");
	}
	return ret;
}


SVBONYDLL_API void setDetector(int d) {
	try {
		detectorIndex = d;
	}
	catch (...) {
		printf("setDetector Error");
	}
}

// これは、エクスポートされたクラスのコンストラクターです。
CSVBONYDLL::CSVBONYDLL()
{
    return;
}

