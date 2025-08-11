using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AutoCell.Demo.Drivers;
using AutoCell.Demo.Models;
using AutoCell.Demo.Storage;
using AutoCell.Demo.Vision;
using Microsoft.Win32;
using OpenCvSharp;
using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows.Media;

namespace AutoCell.Demo.ViewModels
{
  public partial class MainViewModel : ObservableObject
  {
    private IMotionCard _card = new MockMotionCard();
    private readonly ImageProcessor _processor = new();
    private SqlServerStorage? _storage;

    [ObservableProperty] private string selectedAdapter = "MockCard";
    [ObservableProperty] private string status = "未连接";
    [ObservableProperty] private string connectButtonText = "连接";
    [ObservableProperty] private double position;
    [ObservableProperty] private double jogVelocity = 10;
    [ObservableProperty] private string axisStatus = "Axis=0; ServoOff, NotHomed";

    [ObservableProperty] private string cameraPath = "";
    [ObservableProperty] private string templatePath = "";
    [ObservableProperty] private ImageSource? previewImage;
    [ObservableProperty] private string detectStatus = "";
    [ObservableProperty] private double detectScore;
    [ObservableProperty] private string detectPoint = "";
    [ObservableProperty] private string worldPoint = "";
    [ObservableProperty] private string detectMode = "ORB";

    [ObservableProperty] private bool lightOn = true;
    [ObservableProperty] private int lightIntensity = 180;

    [ObservableProperty] private string sqlConnectionString =
      "Server=127.0.0.1;Database=autocell;Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=5;";

    public ObservableCollection<DetectionRecord> Records { get; } = new();

    private void ResolveAdapter(){ _card = SelectedAdapter?.StartsWith("Native")==true ? _card : new MockMotionCard(); }

    [RelayCommand] private async Task ToggleConnect(){
      ResolveAdapter();
      if (!await _card.IsOpenAsync()){ await _card.OpenAsync(); await _card.ServoOnAsync(0); await RefreshState(); Status="已连接"; ConnectButtonText="断开"; }
      else { await _card.CloseAsync(); Status="未连接"; ConnectButtonText="连接"; }
    }
    [RelayCommand] private async Task ServoOn(){ await _card.ServoOnAsync(0); await RefreshState(); }
    [RelayCommand] private async Task Home(){ await _card.HomeAsync(0); await RefreshState(); }
    [RelayCommand] private Task JogPositive()=> _card.JogAsync(0, Math.Abs(JogVelocity));
    [RelayCommand] private Task JogNegative()=> _card.JogAsync(0, -Math.Abs(JogVelocity));
    [RelayCommand] private Task JogStop()=> _card.JogStopAsync(0);
    private async Task RefreshState(){ Position = await _card.GetPositionAsync(0); var st=await _card.GetAxisStateAsync(0);
      AxisStatus=$"Servo={(st.ServoOn? "On":"Off")}, Homed={(st.Homed? "Yes":"No")}, Busy={(st.Busy? "Yes":"No")}, Pos={Position:F3}"; }

    [RelayCommand] private void BrowseCameraPath(){ var dlg=new OpenFileDialog{ Filter="Images/Video|*.png;*.jpg;*.jpeg;*.bmp;*.mp4;*.avi;*.mov"}; if (dlg.ShowDialog()==true) CameraPath=dlg.FileName; }
    [RelayCommand] private void BrowseTemplatePath(){ var dlg=new OpenFileDialog{ Filter="Template|*.png;*.jpg;*.jpeg;*.bmp"}; if (dlg.ShowDialog()==true) TemplatePath=dlg.FileName; }

    [RelayCommand] private async Task GrabOnce(){
      if (string.IsNullOrWhiteSpace(CameraPath)) { DetectStatus="请选择图片/视频路径"; return; }
      Mat frame; var ext=System.IO.Path.GetExtension(CameraPath).ToLowerInvariant();
      if (ext==".mp4"||ext==".avi"||ext==".mov"){ using var cap=new VideoCapture(CameraPath); frame=new Mat(); if(!cap.Read(frame)){ DetectStatus="无法读取视频帧"; return; } }
      else { frame=Cv2.ImRead(CameraPath, ImreadModes.Color); }
      PreviewImage = AutoCell.Demo.Vision.MatConverters.ToImageSource(frame); await Task.CompletedTask;
    }

    [RelayCommand] private async Task Detect(){
      if (string.IsNullOrEmpty(TemplatePath)) { DetectStatus="请选择模板"; return; }
      Mat scene; var ext=System.IO.Path.GetExtension(CameraPath).ToLowerInvariant();
      if (ext==".mp4"||ext==".avi"||ext==".mov"){ using var cap=new VideoCapture(CameraPath); scene=new Mat(); if(!cap.Read(scene)){ DetectStatus="无法读取视频帧"; return; } }
      else { scene=Cv2.ImRead(CameraPath, ImreadModes.Color); }

      var templImg=Cv2.ImRead(TemplatePath, ImreadModes.Color);
      _processor.Library.Add(new TemplateEntry("T1","DemoTemplate", templImg, true));

      var light=new MockLightController(); _processor.BindLight(light);
      light.SetOn(LightOn); light.SetIntensity(0, LightIntensity);

      AutoCell.Demo.Vision.MatchResult r = string.Equals(DetectMode,"EdgeGeo",StringComparison.OrdinalIgnoreCase)
        ? _processor.EdgeGeometricMatch(scene,"T1", passThreshold:0.75)
        : _processor.FeatureMatch(scene,"T1", passThreshold:0.25);

      DetectScore = r.Score; DetectPoint=$"({r.MaxLocPx.X}, {r.MaxLocPx.Y})"; WorldPoint=$"({r.WorldXY.X:F3}, {r.WorldXY.Y:F3})"; DetectStatus=r.Ok? "OK":"NG";
      PreviewImage = AutoCell.Demo.Vision.MatConverters.ToImageSource(scene); await Task.CompletedTask;
    }

    [RelayCommand] private void ApplyLight(){ var light=new MockLightController(); _processor.BindLight(light); light.SetOn(LightOn); light.SetIntensity(0, LightIntensity); }

    [RelayCommand] private async Task ConnectDb(){
      try{ _storage=new SqlServerStorage(SqlConnectionString); await using var conn=new Microsoft.Data.SqlClient.SqlConnection(SqlConnectionString);
        await conn.OpenAsync(); using var cmd=new Microsoft.Data.SqlClient.SqlCommand("SELECT 1", conn); await cmd.ExecuteScalarAsync();
        DetectStatus="数据库连接成功（去点“建表”）"; } catch(Exception ex){ DetectStatus="连接失败: "+ex.Message; }
    }
    [RelayCommand] private async Task EnsureTable(){ if(_storage==null) _storage=new SqlServerStorage(SqlConnectionString); await _storage.EnsureTableAsync(); DetectStatus="表已就绪"; }
    [RelayCommand] private async Task SaveRecord(){
      if(_storage==null){ DetectStatus="请先连接数据库"; return; }
      var rec=new DetectionRecord{ Time=DateTime.Now, X=await _card.GetPositionAsync(0), Y=0, Score=DetectScore, Status=DetectStatus, Notes=$"Px={DetectPoint}; World={WorldPoint}"};
      await _storage.InsertAsync(rec); DetectStatus="记录已保存";
    }
    [RelayCommand] private async Task LoadRecords(){ if(_storage==null) _storage=new SqlServerStorage(SqlConnectionString); var list=await _storage.GetRecentAsync(200); Records.Clear(); foreach(var r in list) Records.Add(r); }
  }
}
