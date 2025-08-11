using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using AutoCell.Demo.Models;

namespace AutoCell.Demo.Drivers
{
  public class MockMotionCard : IMotionCard
  {
    private readonly AxisState _axis = new();
    private bool _open;
    private CancellationTokenSource? _ctsJog;
    public Task OpenAsync(){_open=true;return Task.CompletedTask;}
    public Task CloseAsync(){_open=false;_ctsJog?.Cancel();return Task.CompletedTask;}
    public Task<bool> IsOpenAsync()=>Task.FromResult(_open);
    public Task ServoOnAsync(int axis){_axis.ServoOn=true;return Task.CompletedTask;}
    public async Task HomeAsync(int axis){_axis.Busy=true;await Task.Delay(300);_axis.Position=0;_axis.Homed=true;_axis.Busy=false;}
    public Task<double> GetPositionAsync(int axis)=>Task.FromResult(_axis.Position);
    public Task<AxisState> GetAxisStateAsync(int axis)=>Task.FromResult(_axis);
    public async Task JogAsync(int axis, double velocity){
      _ctsJog?.Cancel(); _ctsJog = new CancellationTokenSource();
      var token=_ctsJog.Token;
      _ = Task.Run(async ()=>{
        double dt=0.01;
        while(!token.IsCancellationRequested){
          _axis.Position += velocity*dt;
          _axis.Velocity = velocity;
          await Task.Delay(TimeSpan.FromSeconds(dt), token);
        }
        _axis.Velocity=0;
      });
      await Task.CompletedTask;
    }
    public Task JogStopAsync(int axis){_ctsJog?.Cancel();return Task.CompletedTask;}
    public Task StopAsync(int axis){_ctsJog?.Cancel();_axis.Velocity=0;return Task.CompletedTask;}
    public async IAsyncEnumerable<double> StreamPositionsAsync(int axis, IEnumerable<double> positions, double dtSeconds, [EnumeratorCancellation] CancellationToken token){
      foreach (var p in positions){
        if (token.IsCancellationRequested) yield break;
        _axis.Position = p; yield return p;
        await Task.Delay(TimeSpan.FromSeconds(dtSeconds), token);
      }
    }
  }
}
