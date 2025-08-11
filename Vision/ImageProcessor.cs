using System;
using System.Collections.Generic;
using System.Linq;
using OpenCvSharp;

namespace AutoCell.Demo.Vision
{
    public class TemplateEntry
    {
        public string Id { get; }
        public string Label { get; }
        public Mat TemplateBgr { get; }
        public Mat TemplateGray { get; }
        public Mat TemplateEdges { get; }
        public KeyPoint[]? Keypoints { get; }
        public Mat? Descriptors { get; }

        public TemplateEntry(string id, string label, Mat templateBgr, bool buildFeatures = true)
        {
            Id = id;
            Label = label;

            // 统一到 BGR24，避免后续颜色空间歧义
            if (templateBgr == null || templateBgr.Empty())
                throw new ArgumentException("Template image is null or empty.", nameof(templateBgr));

            if (templateBgr.Type() == MatType.CV_8UC3)
            {
                TemplateBgr = templateBgr.Clone();
            }
            else if (templateBgr.Channels() == 4)
            {
                TemplateBgr = new Mat();
                Cv2.CvtColor(templateBgr, TemplateBgr, ColorConversionCodes.BGRA2BGR);
            }
            else if (templateBgr.Channels() == 1)
            {
                TemplateBgr = new Mat();
                Cv2.CvtColor(templateBgr, TemplateBgr, ColorConversionCodes.GRAY2BGR);
            }
            else
            {
                TemplateBgr = new Mat();
                templateBgr.ConvertTo(TemplateBgr, MatType.CV_8UC3);
            }

            // 灰度 & 边缘
            TemplateGray = new Mat();
            Cv2.CvtColor(TemplateBgr, TemplateGray, ColorConversionCodes.BGR2GRAY);

            TemplateEdges = new Mat();
            // 轻微平滑后再 Canny，边缘更稳
            using (var blur = new Mat())
            {
                Cv2.GaussianBlur(TemplateGray, blur, new Size(3, 3), 0);
                Cv2.Canny(blur, TemplateEdges, 50, 150);
            }

            // ORB 特征
            if (buildFeatures)
            {
                using var orb = ORB.Create(1000);
                var desc = new Mat();                            // ★ 先创建 Mat
                orb.DetectAndCompute(TemplateGray, null, out KeyPoint[] kps, desc);
                Keypoints = kps ?? Array.Empty<KeyPoint>();
                Descriptors = desc.Empty() ? null : desc.Clone(); // ★ Mat.Clone()
            }
            else
            {
                Keypoints = Array.Empty<KeyPoint>();
                Descriptors = null;
            }
        }

    }

    public class TemplateLibrary
    {
        private readonly Dictionary<string, TemplateEntry> _dict = new();
        public void Add(TemplateEntry t)=>_dict[t.Id]=t;
        public bool TryGet(string id, out TemplateEntry t)=>_dict.TryGetValue(id, out t!);
        public IEnumerable<TemplateEntry> All()=>_dict.Values;
        public int Count=>_dict.Count;
    }

    public class Calibration
    {
        public Mat? Hpx2mm { get; private set; }
        public Mat? Hmm2px { get; private set; }
        public void SetPlaneHomography(Mat H)
        {
            if (H == null || H.Empty() || H.Rows != 3 || H.Cols != 3)
            {
                Hpx2mm = null;
                Hmm2px = null;
                return;
            }

            Hpx2mm = H.Clone();
            Hmm2px = Hpx2mm.Inv();
        }

        public Point2d PixelToWorld(Point2d p){
            if (Hpx2mm is null) return p;
            using var src=new Mat(3,1,MatType.CV_64FC1,new double[]{p.X,p.Y,1});
            using var expr = Hpx2mm * src;
            using var dst = expr.ToMat();
            var w = dst.At<double>(2,0);
            return new Point2d(dst.At<double>(0,0)/w, dst.At<double>(1,0)/w);
        }
    }

    public interface ILightController{ void SetOn(bool on); void SetIntensity(int ch,int val); bool IsOn{get;} int GetIntensity(int ch); }
    public class MockLightController: ILightController{
        private bool _on; private readonly Dictionary<int,int> _map=new();
        public bool IsOn=>_on; public void SetOn(bool on){_on=on;}
        public void SetIntensity(int ch,int val){_map[ch]=Math.Clamp(val,0,255);} public int GetIntensity(int ch)=>_map.TryGetValue(ch,out var v)?v:0;
    }

    public class MatchResult
    {
        public string TemplateId { get; set; } = ""; public string TemplateLabel { get; set; } = "";
        public Point MaxLocPx { get; set; } public double Score { get; set; }
        public RotatedRect? FoundBoxPx { get; set; } public Point2d WorldXY { get; set; }
        public bool Ok { get; set; } public string Mode { get; set; } = "";
    }

    public class ImageProcessor
    {
        private readonly TemplateLibrary _lib=new(); private readonly Calibration _calib=new(); private ILightController? _light;
        public TemplateLibrary Library=>_lib; public Calibration Calib=>_calib; public void BindLight(ILightController c)=>_light=c;
        public string AddTemplate(string id,string label,Mat img,bool buildFeatures=true){ _lib.Add(new TemplateEntry(id,label,img,buildFeatures)); return id; }
        public void PrepareLighting(int ch=0,int intensity=180,bool ensureOn=true){ if(_light==null)return; _light.SetIntensity(ch,intensity); if(ensureOn && !_light.IsOn) _light.SetOn(true); }
        public void TeardownLighting(bool turnOff=false){ if(_light==null)return; if(turnOff) _light.SetOn(false); }

        public MatchResult EdgeGeometricMatch(Mat sceneBgr, string templateId, double[]? scales=null, double[]? anglesDeg=null, double passThreshold=0.7){
            if(!_lib.TryGet(templateId,out var t)) throw new ArgumentException($"Template '{templateId}' not found.");
            using var sceneGray=new Mat(); Cv2.CvtColor(sceneBgr,sceneGray,ColorConversionCodes.BGR2GRAY);
            using var sceneEdges=new Mat(); Cv2.Canny(sceneGray,sceneEdges,50,150);
            scales = scales ?? new double[]{0.9,1.0,1.1};
            anglesDeg = anglesDeg ?? new double[]{-10,0,10};

            double bestScore=double.NegativeInfinity; Point bestLoc=default; Size bestSize=default; double bestAng=0;
            foreach(var s in scales){
                using var scaled=new Mat(); Cv2.Resize(t.TemplateEdges, scaled, new Size(0,0), s, s);
                if (scaled.Rows<8 || scaled.Cols<8) continue;
                foreach(var ang in anglesDeg){
                    using var rotated=RotateImageKeepSize(scaled, ang, Scalar.Black);
                    int cols=sceneEdges.Cols-rotated.Cols+1, rows=sceneEdges.Rows-rotated.Rows+1;
                    if (cols<=0 || rows<=0) continue;
                    using var result=new Mat(rows,cols,MatType.CV_32FC1);
                    Cv2.MatchTemplate(sceneEdges, rotated, result, TemplateMatchModes.CCoeffNormed);
                    OpenCvSharp.Point minLoc, maxLoc; double minVal, maxVal;
                    Cv2.MinMaxLoc(result, out minVal, out maxVal, out minLoc, out maxLoc);
                    if (maxVal>bestScore){ bestScore=maxVal; bestLoc=maxLoc; bestSize=rotated.Size(); bestAng=ang; }
                }
            }
            var centerPx=new Point2d(bestLoc.X+bestSize.Width/2.0, bestLoc.Y+bestSize.Height/2.0);
            var centerMm=_calib.PixelToWorld(centerPx);
            return new MatchResult{ TemplateId=t.Id, TemplateLabel=t.Label, MaxLocPx=bestLoc, Score=bestScore,
                FoundBoxPx=new RotatedRect(new Point2f((float)centerPx.X,(float)centerPx.Y), new Size2f(bestSize.Width,bestSize.Height),(float)bestAng),
                WorldXY=centerMm, Ok=bestScore>=passThreshold, Mode="EdgeGeo"};
        }

        public MatchResult FeatureMatch(Mat sceneBgr, string templateId,
                                        double passThreshold = 0.25,
                                        int minGoodMatches = 10,
                                        double ransacReprojThreshold = 3.0)
        {
            if (!_lib.TryGet(templateId, out var templ))
                throw new ArgumentException($"Template '{templateId}' not found.");

            using var sceneGray = new Mat();
            Cv2.CvtColor(sceneBgr, sceneGray, ColorConversionCodes.BGR2GRAY);

            // ORB：desc2 用 Mat 接收（避免 OutputArray）
            using var orb = ORB.Create(2000);
            var desc2 = new Mat(); // ★
            orb.DetectAndCompute(sceneGray, null, out KeyPoint[] kps2, desc2);

            if (templ.Descriptors is null || desc2.Empty())
                return new MatchResult { TemplateId = templ.Id, TemplateLabel = templ.Label, Score = 0, Ok = false, Mode = "ORB" };

            using var matcher = new BFMatcher(NormTypes.Hamming, false);
            var knn = matcher.KnnMatch(templ.Descriptors, desc2, 2);

            var good = new List<DMatch>();
            foreach (var pair in knn)
            {
                if (pair.Length < 2) continue;
                var m = pair[0];
                var n = pair[1];
                if (m.Distance < 0.75 * n.Distance) good.Add(m);
            }

            if (good.Count < minGoodMatches)
            {
                return new MatchResult
                {
                    TemplateId = templ.Id,
                    TemplateLabel = templ.Label,
                    Score = (double)good.Count / Math.Max(1, minGoodMatches),
                    Ok = false,
                    Mode = "ORB"
                };
            }

            // 点数组（Point2f[]）
            var srcPts = good.Select(g => templ.Keypoints![g.QueryIdx].Pt).ToArray();
            var dstPts = good.Select(g => kps2[g.TrainIdx].Pt).ToArray();

            // —— 单应性
            using var srcMat = Mat.FromArray(srcPts); // Nx1, CV_32FC2
            using var dstMat = Mat.FromArray(dstPts); // Nx1, CV_32FC2

            // RANSAC 求单应性（返回 Mat）
            Mat H = Cv2.FindHomography(srcMat, dstMat, HomographyMethods.Ransac, ransacReprojThreshold);

            // 健壮性检查：空矩阵或尺寸不为 3x3 都视为失败
            if (H.Empty() || H.Rows != 3 || H.Cols != 3)
            {
                return new MatchResult
                {
                    TemplateId = templ.Id,
                    TemplateLabel = templ.Label,
                    Score = (double)good.Count / Math.Max(1, minGoodMatches),
                    Ok = false,
                    Mode = "ORB"
                };
            }


            // 角点 → Mat → 透视变换
            int w = templ.TemplateGray.Cols, h = templ.TemplateGray.Rows;
            var corners = new[] { new Point2f(0, 0), new Point2f(w, 0), new Point2f(w, h), new Point2f(0, h) };

            using var cornersMat = Mat.FromArray(corners); // 4x1, CV_32FC2
            using var projected = new Mat();               // 4x1, CV_32FC2
            Cv2.PerspectiveTransform(cornersMat, projected, H);

            var pts = new List<Point2f>(4);
            for (int i = 0; i < 4; i++)
            {
                var v = projected.At<Vec2f>(i);
                pts.Add(new Point2f(v.Item0, v.Item1));
            }

            var rr = Cv2.MinAreaRect(pts);
            var centerPx = new Point2d(rr.Center.X, rr.Center.Y);
            var centerMm = _calib.PixelToWorld(centerPx);

            double score = Math.Min(1.0, good.Count / 50.0);

            return new MatchResult
            {
                TemplateId = templ.Id,
                TemplateLabel = templ.Label,
                Score = score,
                FoundBoxPx = rr,
                MaxLocPx = new Point((int)rr.Center.X, (int)rr.Center.Y),
                WorldXY = centerMm,
                Ok = score >= passThreshold,
                Mode = "ORB"
            };
        }


        public MatchResult AutoSelectBest(Mat sceneBgr, bool useFeature=true){
            if(_lib.Count==0) throw new InvalidOperationException("Template library is empty.");
            MatchResult? best=null;
            foreach(var t in _lib.All()){
                var r = useFeature ? FeatureMatch(sceneBgr,t.Id) : EdgeGeometricMatch(sceneBgr,t.Id);
                if (best==null || r.Score>best.Score) best=r;
            }
            return best!;
        }

        private static Mat RotateImageKeepSize(Mat src,double angleDeg, Scalar border){
            var center=new Point2f(src.Cols/2f,src.Rows/2f);
            using var M=Cv2.GetRotationMatrix2D(center, angleDeg, 1.0);
            var dst=new Mat(src.Size(), src.Type());
            Cv2.WarpAffine(src,dst,M,src.Size(),InterpolationFlags.Linear,BorderTypes.Constant,border);
            return dst;
        }
    }

    public static class MatConverters
    {
        public static System.Windows.Media.ImageSource ToImageSource(Mat mat){
            Mat bgr=mat;
            if (mat.Type()!=MatType.CV_8UC3){
                bgr=new Mat();
                if (mat.Channels()==1) Cv2.CvtColor(mat,bgr,ColorConversionCodes.GRAY2BGR);
                else Cv2.CvtColor(mat,bgr,ColorConversionCodes.BGRA2BGR);
            }
            int stride=bgr.Cols*3;
            return System.Windows.Media.Imaging.BitmapSource.Create(
                bgr.Cols,bgr.Rows,96,96,
                System.Windows.Media.PixelFormats.Bgr24,null,
                bgr.Data, stride*bgr.Rows, stride);
        }
    }
}
