using ASCOM.Astrometry;
using ASCOM.DeviceInterface;
using ASCOM.DriverAccess;
using ASCOM.Utilities;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SynScanControl
{
    /// <summary>
    /// ASCOM utility
    /// Created by M.Takesa 27-Nov-2022
    /// </summary>
    internal class Ascom_util
    {
        static System.IntPtr m_ptr;

        //delegate
        static UpdateTelescopeInfo _UpdateTelescopeInfo;
        static UpdateTextBoxSynScanInfo _UpdateTextBoxSynScanInfo;

        static public void Setup_delegate(FormMain f) {
            _UpdateTelescopeInfo = new UpdateTelescopeInfo(f.UpdateTelescopeInfo);
            _UpdateTextBoxSynScanInfo = new UpdateTextBoxSynScanInfo(f.UpdateTextBoxSynScanInfo);
        }


        static public void DriverAccessExamples()
        {
            string progID;

            Util U = new Util();

#region Focuser
            Console.WriteLine("\r\nFocuser:");
            progID = Focuser.Choose("ASCOM.Simulator.Focuser");        // Pre-select simulator (typ.)
            if (progID != "")
            {
                Focuser F = new Focuser(progID);
                F.Link = true;
                Console.WriteLine("  Connected to " + progID);
                Console.WriteLine("  Current position is " + F.Position);
                int nfp = (int)(0.7 * F.Position);
                Console.Write("  Moving to " + nfp);
                F.Move(nfp);
                while (F.IsMoving)
                {
                    Console.Write(".");
                    U.WaitForMilliseconds(333);
                }
                Console.WriteLine("\r\n  Move complete. New position is " + F.Position.ToString());
                F.Link = false;
                F.Dispose();                                    // Release this now, not at exit (typ.)
            }
#endregion

#region Telescope
            Console.WriteLine("\r\nTelescope:");
            progID = Telescope.Choose("ASCOM.Simulator.Telescope");
            if (progID != "")
            {
                Telescope T = new Telescope(progID);
                T.Connected = true;
                Console.WriteLine("  Connected to " + progID);
                Console.WriteLine("  Current LST = " + U.HoursToHMS(T.SiderealTime));
                Console.WriteLine("  Current RA  = " + U.HoursToHMS(T.RightAscension));
                Console.WriteLine("  Current DEC = " + U.DegreesToDMS(T.Declination));
                Console.WriteLine("  CanSetTracking = " + T.CanSetTracking);
                if (T.CanSetTracking)
                {
                    Console.WriteLine("  Turning Tracking off...");
                    T.Tracking = false;
                    Console.WriteLine("  Tracking is now " + (T.Tracking ? "on" : "off") + ".");
                    Console.WriteLine("  Wait 5 seconds...");
                    U.WaitForMilliseconds(5000);
                    Console.WriteLine("  Turning Tracking back on...");
                    T.Tracking = true;
                }
                Console.WriteLine("  Latitude = " + U.DegreesToDMS(T.SiteLatitude));
                Console.WriteLine("  Longitude = " + U.DegreesToDMS(T.SiteLongitude));
                Console.Write("  Slewing to point 1");
                //T.SlewToCoordinatesAsync(T.SiderealTime - 2, (T.SiteLatitude > 0 ? +55 : -55));
                T.SlewToCoordinatesAsync(T.SiderealTime - 2, (T.SiteLongitude > 0 ? +55 : -55));
                while (T.Slewing)
                {
                    Console.Write(".");
                    U.WaitForMilliseconds(300);
                }
                Console.WriteLine("\r\n  Slew complete.");
                Console.Write("  Slewing to point 2");
                T.SlewToCoordinatesAsync(T.SiderealTime + 2, (T.SiteLatitude > 0 ? +35 : -35));
                while (T.Slewing)
                {
                    Console.Write(".");
                    U.WaitForMilliseconds(300);
                }
                Console.WriteLine("\r\n  Slew complete.");
                IAxisRates AxR = T.AxisRates(TelescopeAxes.axisPrimary);
                Console.WriteLine("  " + AxR.Count + " rates");
                if (AxR.Count == 0)
                    Console.WriteLine("  Empty AxisRates");
                else
                    foreach (IRate r in AxR)
                        Console.WriteLine("  Max=" + r.Maximum + " Min=" + r.Minimum);
                ITrackingRates TrR = T.TrackingRates;
                if (TrR.Count == 0)
                    Console.WriteLine("  Empty TrackingRates!");
                else
                    foreach (DriveRates dr in TrR)
                        Console.WriteLine("  DriveRate=" + dr);
                T.Connected = false;
                T.Dispose();
            }
#endregion

#region Camera
            Console.WriteLine("\r\nCamera:");
            progID = Camera.Choose("ASCOM.Simulator.Camera");
            if (progID != "")
            {
                Camera C = new Camera(progID);
                C.Connected = true;
                Console.WriteLine("  Connected to " + progID);
                Console.WriteLine("  Description = " + C.Description);
                Console.WriteLine("  Pixel size = " + C.PixelSizeX + " * " + C.PixelSizeY);
                Console.WriteLine("  Camera size = " + C.CameraXSize + " * " + C.CameraYSize);
                Console.WriteLine("  Max Bin = " + C.MaxBinX + " * " + C.MaxBinY);
                Console.WriteLine("  Bin = " + C.BinX + " * " + C.BinY);
                Console.WriteLine("  MaxADU = " + C.MaxADU);
                Console.WriteLine("  CameraState = " + C.CameraState.ToString());
                Console.WriteLine("  CanAbortExposure = " + C.CanAbortExposure);
                Console.WriteLine("  CanAsymmetricBin = " + C.CanAsymmetricBin);
                Console.WriteLine("  CanGetCoolerPower = " + C.CanGetCoolerPower);
                Console.WriteLine("  CanPulseGuide = " + C.CanPulseGuide);
                Console.WriteLine("  CanSetCCDTemperature = " + C.CanSetCCDTemperature);
                Console.WriteLine("  CanStopExposure = " + C.CanStopExposure);
                try
                {
                    Console.WriteLine("  CCDTemperature = " + C.CCDTemperature);
                } catch (Exception ex)
                {
                    Console.WriteLine(ex.Message);
                }
                if (C.CanGetCoolerPower)
                    Console.WriteLine("  CoolerPower = " + C.CoolerPower);
                try
                {
                    Console.WriteLine("  ElectronsPerADU = " + C.ElectronsPerADU);
                } catch (Exception ex)
                {
                    Console.WriteLine(ex.Message);
                }
                try
                {
                    Console.WriteLine("  FullWellCapacity = " + C.FullWellCapacity);
                } catch (Exception ex)
                {
                    Console.WriteLine(ex.Message);
                }
                Console.WriteLine("  HasShutter = " + C.HasShutter);
                try
                {
                    Console.WriteLine("  HeatSinkTemperature = " + C.HeatSinkTemperature);
                } catch (Exception ex)
                {
                    Console.WriteLine(ex.Message);
                }

                if (C.CanPulseGuide)
                    Console.WriteLine("  IsPulseGuiding = " + C.IsPulseGuiding);
                //Console.Write("  Take 15 second image");
                //C.StartExposure(15.0, true);
                Console.Write("  Take 1 second image");
                C.StartExposure(1.0, true);
                while (!C.ImageReady)
                {
                    Console.Write(".");
                    U.WaitForMilliseconds(300);
                }
                Console.WriteLine("\r\n  Exposure complete, ready for download.");
                Console.WriteLine("  CameraState = " + C.CameraState.ToString());
                Console.WriteLine("  LastExposureDuration = " + C.LastExposureDuration);
                Console.WriteLine("  LastExposureStartTime = " + C.LastExposureStartTime);
                try
                {
                    int[,] imgArray = (int[,])C.ImageArray;
                    Console.WriteLine("  Array is " + (imgArray.GetUpperBound(0) + 1) + " by " + (imgArray.GetUpperBound(1) + 1));

                    //SVBONY_DLLで表示テスト
                    // アンマネージド配列のメモリ確保
                    //m_ptr = Marshal.AllocCoTaskMem(Marshal.SizeOf(typeof(SvbonyDllData2)) );

                    //SvbonyDllData2 data = new SvbonyDllData2();
                    //data.width = imgArray.GetUpperBound(0) + 1;
                    //data.height = imgArray.GetUpperBound(1) + 1;
                    ////data.width = 100;
                    ////data.height = 100;
                    //data.img = new int[data.width * data.height];
                    ////int[] img2= new int[data.width * data.height];
                    //int i = 0;
                    //for (int h=0;i<data.height;h++)
                    //{
                    //    for (int w=0;w<data.width;w++)
                    //    {
                    //        data.img[i] = imgArray[w, h];
                    //        //img2[i] = imgArray[w, h];
                    //        i++;
                    //    }
                    //}

                    ////SvbonyDll.show(img2);
                    //SvbonyDll.show(ref data);
                    ////SvbonyDll.show(data);
                    ////SvbonyDll.show(m_ptr);
                    //// アンマネージドのメモリを解放 
                    ////Marshal.FreeCoTaskMem(m_ptr);

                }
                catch (Exception ex)
                {
                    Console.WriteLine(ex.Message);
                }
                C.Connected = false;
                C.Dispose();
            }
#endregion

#region FilterWheel
            Console.WriteLine("\r\nFilterWheel:");
            progID = FilterWheel.Choose("ASCOM.Simulator.FilterWheel");
            if (progID != "")
            {
                FilterWheel fw = new FilterWheel(progID);
                fw.Connected = true;
                Console.WriteLine("  Position = " + fw.Position);
                string[] names = fw.Names;
                Console.WriteLine("  There are " + names.Length + " filters:\r\n  ");
                for (int i = 0; i < names.Length; i++)
                {
                    Console.Write(names[i] + " ");
                }
                Console.WriteLine("");
                fw.Connected = false;
                fw.Dispose();
            }
#endregion

#region Rotator
            Console.WriteLine("\r\nRotator:");
            progID = Rotator.Choose("ASCOM.Simulator.Rotator");
            if (progID != "")
            {
                Rotator R = new Rotator(progID);
                R.Connected = true;
                Console.WriteLine("  Position = " + R.Position);
                float np = R.Position + 60;
                if (np >= 360) np -= 360;
                Console.Write("  Rotating to " + np.ToString("0"));
                R.MoveAbsolute(np);
                while (R.IsMoving)
                {
                    Console.Write(".");
                    U.WaitForMilliseconds(300);
                }
                Console.WriteLine("\r\n  Rotation complete.");
                R.Connected = false;
                R.Dispose();
            }
#endregion

#region Dome
            Console.WriteLine("\r\nDome:");
            progID = Dome.Choose("ASCOM.Simulator.Dome");
            if (progID != "")
            {
                Dome D = new Dome(progID);
                D.Connected = true;
                Console.WriteLine("  Description = " + D.Description);
                Console.WriteLine("  Name = " + D.Name);
                if (D.CanSetAzimuth)
                {
                    Console.WriteLine("  This is a rotatable dome");
                    Console.WriteLine("  Current slit azimuth = " + D.Azimuth.ToString("0.0"));
                    double z = D.Azimuth + 60;
                    if (z >= 360) z -= 360;
                    D.SlewToAzimuth(z);
                    Console.Write("  Rotating to azimuth " + z.ToString("0"));
                    while (D.Slewing)
                    {
                        Console.Write(".");
                        U.WaitForMilliseconds(300);
                    }
                    Console.WriteLine("\r\n  Rotation complete.");
                }
                if (D.CanSetShutter)
                {
                    if (D.CanSetAzimuth)
                        Console.WriteLine("  This dome has a controllable shutter");
                    else
                        Console.WriteLine("  This is a roll-off roof");
                    Console.WriteLine("  It is currently " + D.ShutterStatus.ToString());
                    switch (D.ShutterStatus)
                    {
                        case ShutterState.shutterClosed:
                            Console.Write("  Opening");
                            D.OpenShutter();
                            while (D.ShutterStatus != ShutterState.shutterOpen &&
                                    D.ShutterStatus != ShutterState.shutterError)
                            {
                                Console.Write(".");
                                U.WaitForMilliseconds(300);
                            }
                            Console.WriteLine("\r\n  It is now " + D.ShutterStatus.ToString());
                            break;
                        case ShutterState.shutterOpen:
                            Console.Write("  Closing");
                            D.CloseShutter();
                            while (D.ShutterStatus != ShutterState.shutterClosed &&
                                    D.ShutterStatus != ShutterState.shutterError)
                            {
                                Console.Write(".");
                                U.WaitForMilliseconds(300);
                            }
                            Console.WriteLine("\r\n  It is now " + D.ShutterStatus.ToString());
                            break;
                        case ShutterState.shutterError:
                            Console.WriteLine("  ** cannot do anything right now **");
                            break;
                        default:
                            Console.WriteLine("  ** it's moving so can't do anythjing else  now **");
                            break;
                    }
                }
                D.Connected = false;
                D.Dispose();
            }
#endregion

            Console.Write("\r\nPress enter to quit...");
            //Console.ReadLine();
        }


        private static Telescope T=null;
        private static Util U = null;
        private static string progID="";
        private const string SYNSCAN = "ASCOM.SynScanMobile.Telescope";

        /// <summary>
        /// SynScan Test
        /// Created by M.Takesa 28-Nov-2022
        /// </summary>
        /// public static void SynScanTest(ref TextBox tb)
        public static bool SynScanTest()
        {
            bool ret=false;
            try
            {
                TextBox tb = new TextBox();
                tb.Text = ""; //clear
                _UpdateTextBoxSynScanInfo("$CLR"); //clear
                //string progID="";

                //const string SYNSCAN = "ASCOM.SynScanMobile.Telescope";
                U = new Util();

                if (T is null)
                {
                    //初回のみ選択
                    progID = Telescope.Choose(SYNSCAN);
                }

                if (progID==SYNSCAN)
                {
                    if (T is null)
                    {
                        T = new Telescope(progID);
                        //T.SetupDialog(); //設定ダイアログ表示

                    }
                    //Telescope T = new Telescope(progID);
                    //T.Connected = true;

                    if (!T.Connected)
                    {
                        T.Connected = true;
                    } else
                    {
                        T.Connected = false;
                    }

                    _UpdateTelescopeInfo(T,U); //FormMain表示更新

                    Debug.WriteLine($"Description: {T.Description}");
                    Debug.WriteLine($"DriverInfo: {T.DriverInfo}");
                    Debug.WriteLine($"DriverVersion: {T.DriverVersion}");
                    Debug.WriteLine($"InterfaceVersion: {T.InterfaceVersion}");
                    Debug.WriteLine($"Name: {T.Name}");


                    //ITelescopeV3 Properties
                    //textBoxSynScanInfoへ出力
                    addTextLine("Description", T.Description);
                    addTextLine("DriverInfo", T.DriverInfo);
                    addTextLine("DriverVersion", T.DriverVersion);
                    addTextLine("InterfaceVersion", T.InterfaceVersion);
                    addTextLine("Name", T.Name);
                    addTextLine("接続 Connected", T.Connected);

                    if (T.Connected) //接続時のみ実行
                    {
                        addTextLine("旋回 Slewing", T.Slewing);
                        try
                        {
                            addTextLine("TargetDeclination", T.TargetDeclination);
                            addTextLine("TargetRightAscension", T.TargetRightAscension);
                        }
                        catch (Exception e)
                        {
                            addTextLine("TargetDeclination", "-----");
                            addTextLine("TargetRightAscension", "-----");
                        }


                        tb.Text += Environment.NewLine;

                        addTextLine("UTCDate", T.UTCDate);
                        addTextLine("恒星時 SiderealTime", T.SiderealTime);

                        addTextLine("モード AlignmentMode", T.AlignmentMode);

                        addTextLine("方位角 Azimuth", T.Azimuth);
                        addTextLine("高度 Altitude", T.Altitude);

                        addTextLine("赤経 RightAscension", T.RightAscension);
                        addTextLine("RightAscensionRate", T.RightAscensionRate);
                        addTextLine("赤緯 Declination", T.Declination);
                        addTextLine("DeclinationRate", T.DeclinationRate);

                        addTextLine("恒星追尾駆動 Tracking", T.Tracking);
                        addTextLine("TrackingRate", T.TrackingRate);
                        addTextLine("TrackingRates Count", T.TrackingRates.Count);
                        foreach (DriveRates dr in T.TrackingRates)
                        {
                            addTextLine($"TrackingRates ", dr);
                        }
                        addTextLine("観測地緯度 SiteLatitude", T.SiteLatitude);
                        addTextLine("観測地経度 SiteLongitude", T.SiteLongitude);
                        addTextLine("観測地高度 SiteElevation", T.SiteElevation);

                        //addTextLine("ApertureArea", T.ApertureArea);
                        //addTextLine("ApertureDiameter", T.ApertureDiameter);
                        addTextLine("AtHome", T.AtHome);
                        addTextLine("AtPark", T.AtPark);
                        addTextLine("CanFindHome", T.CanFindHome);
                        addTextLine("CanPark", T.CanPark);
                        addTextLine("CanPulseGuide", T.CanPulseGuide);
                        addTextLine("CanSetDeclinationRate", T.CanSetDeclinationRate);
                        addTextLine("CanSetGuideRates", T.CanSetGuideRates);
                        addTextLine("CanSetPark", T.CanSetPark);
                        addTextLine("CanSetPierSide", T.CanSetPierSide);
                        addTextLine("CanSetRightAscensionRate", T.CanSetRightAscensionRate);
                        addTextLine("CanSetTracking", T.CanSetTracking);
                        addTextLine("CanSlew", T.CanSlew);
                        addTextLine("CanSlewAltAz", T.CanSlewAltAz);
                        addTextLine("CanSlewAltAzAsync", T.CanSlewAltAzAsync);
                        addTextLine("CanSlewAsync", T.CanSlewAsync);
                        addTextLine("CanSyncAltAz", T.CanSyncAltAz);
                        addTextLine("CanUnpark", T.CanUnpark);
                        addTextLine("DoesRefraction", T.DoesRefraction);
                        addTextLine("赤道儀 EquatorialSystem", T.EquatorialSystem);
                        //addTextLine("FocalLength", T.FocalLength);
                        addTextLine("GuideRateDeclination", T.GuideRateDeclination);
                        addTextLine("GuideRateRightAscension", T.GuideRateRightAscension);
                        addTextLine("IsPulseGuiding", T.IsPulseGuiding);
                        addTextLine("SideOfPier", T.SideOfPier);
                        //addTextLine("SlewSettleTime", T.SlewSettleTime);
                        addTextLine("SupportedActions Count", T.SupportedActions.Count);
                        //action
                        //addTextLine("CommandString test",T.CommandString("ServerVersion", false));
                        //addTextLine("CommandString test", T.CommandString("TrackingGet", false));

                        foreach (IRate rate in T.AxisRates(TelescopeAxes.axisPrimary))
                        {
                            addTextLine("AxisRates axisPrimary min", rate.Minimum);
                            addTextLine("AxisRates axisPrimary max", rate.Maximum);
                        }
                        foreach (IRate rate in T.AxisRates(TelescopeAxes.axisSecondary))
                        {
                            addTextLine("AxisRates axisSecondary min", rate.Minimum);
                            addTextLine("AxisRates axisSecondary max", rate.Maximum);
                        }

                        //ArrayList support = T.SupportedActions;
                        //foreach (string act in support)
                        //{
                        //    Debug.WriteLine($"SupportAction: {act}");
                        //}

                        //bool comBool = T.CommandBool("ServerVersion", true);
                        //string act2 = T.Action("ServerVersion", "");
                    }
                }
                else
                {
                    MessageBox.Show($"SynScan App ではありません \n {progID}", "SynScanTest", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                ret = T.Connected;
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex.Message);
                MessageBox.Show(ex.Message, "SynScan", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            return ret;

        }

        //private static void addTextLine(TextBox tb, string name, object value)
        private static void addTextLine(string name, object value)
        {
            //tb.Text += $"{name}: {value}{Environment.NewLine}";
            _UpdateTextBoxSynScanInfo($"{name}: {value}{Environment.NewLine}");
        }

        public static void UpdateUI()
        {
            try
            {
                if (!(T is null))
                {
                    _UpdateTelescopeInfo(T,U);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex.Message);
            }
        }

        public static void Move(string direction)
        {
            switch (direction)
            {
                case "U":
                    T.MoveAxis(TelescopeAxes.axisSecondary, 1);
                    break;
                case "~U":
                    T.MoveAxis(TelescopeAxes.axisSecondary, 0);
                    break;
                case "D":
                    T.MoveAxis(TelescopeAxes.axisSecondary, -1);
                    break;
                case "~D":
                    T.MoveAxis(TelescopeAxes.axisSecondary, 0);
                    break;

                case "L":
                    T.MoveAxis(TelescopeAxes.axisPrimary, -1);
                    break;
                case "~L":
                    T.MoveAxis(TelescopeAxes.axisPrimary, 0);
                    break;
                case "R":
                    T.MoveAxis(TelescopeAxes.axisPrimary, 1);
                    break;
                case "~R":
                    T.MoveAxis(TelescopeAxes.axisPrimary, 0);
                    break;
            }

        }

    }

}


