# AutoCell.Demo 

## 运行
1. VS2022 打开 `AutoCell.Demo.csproj`（或 `dotnet run`，需 .NET 8）。
2. SQL Server 执行：`CREATE DATABASE autocell;`
3. 程序连接串（Windows 身份验证）：
   `Server=127.0.0.1;Database=autocell;Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=5;`
4. 连接→建表；选择图片/视频与模板，选模式（ORB/EdgeGeo），采集一帧→检测；保存结果→刷新。
# Vision
