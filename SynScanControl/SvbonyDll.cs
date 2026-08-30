using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace SynScanControl
{
    [StructLayout(LayoutKind.Sequential)]
    public struct SvbonyDllTestData
    {
        public int test1;
        public int test2;
        public double test3;
    }

    public struct SvbonyDllParamData
    {
        public int cameraID;
        public int width;
        public int width_max;
        public int height;
        public int height_max;
        public int gain;
        public int gain_min;
        public int gain_max;
        public int exposure;
        public int exposure_min;
        public int exposure_max;

    }

    public  struct RoiSize
    {
        public int width;
        public int height;

        public RoiSize(int width,int height)
        {
            this.width = width;
            this.height = height;
        }

        public override string ToString()
        {
            return $"解像度 {width} x {height}";
        }
    }
    //[StructLayout(LayoutKind.Sequential)]
    //public struct SvbonyDllData2
    //{
    //    public int width;
    //    public int height;
    //    //固定長配列
    //    //[MarshalAs(UnmanagedType.ByValArray, SizeConst = 100 * 100)] //固定長配列
    //    [MarshalAs(UnmanagedType.ByValArray, SizeConst = 1920 * 1080)] //固定長配列
    //    public int[] img;
    //}

    public static class SvbonyDll
    {
        [DllImport("SVBONYDLL.dll")]
        public static extern int fnSVBONYDLL();

        [DllImport("SVBONYDLL.dll")]
        public static extern int test();
        [DllImport("SVBONYDLL.dll")]
        public static extern int open();
        [DllImport("SVBONYDLL.dll")]
        public static extern int take(ref SvbonyDllTestData data);
        //[DllImport("SVBONYDLL.dll", CallingConvention = CallingConvention.Cdecl)]
        //public static extern void takeAPicture(System.IntPtr data);

        [DllImport("SVBONYDLL.dll")]
        public static extern int getParams(ref SvbonyDllParamData data);
        [DllImport("SVBONYDLL.dll")]
        public static extern int setSize(int width,int height);
        [DllImport("SVBONYDLL.dll")]
        public static extern int setGain(int gain);
        [DllImport("SVBONYDLL.dll")]
        public static extern int setExposure(long exposure);
        [DllImport("SVBONYDLL.dll")]
        public static extern int setDetector(int detector);


        [DllImport("SVBONYDLL.dll")]
        public static extern int close();

        [DllImport("SVBONYDLL.dll")]
        public static extern int whiteBalance();

        ////[DllImport("SVBONYDLL.dll")]
        ////public static extern void show(ref SvbonyDllData2 data);
        //[DllImport("SVBONYDLL.dll", CallingConvention = CallingConvention.Cdecl)]
        //public static extern void show(ref SvbonyDllData2 data);
        ////public static extern void show(int[] data);

    }
}
