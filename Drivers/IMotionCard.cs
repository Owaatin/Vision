using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AutoCell.Demo.Models;

namespace AutoCell.Demo.Drivers
{
  public interface IMotionCard
  {
    Task OpenAsync();
    Task CloseAsync();
    Task<bool> IsOpenAsync();
    Task ServoOnAsync(int axis);
    Task HomeAsync(int axis);
    Task<double> GetPositionAsync(int axis);
    Task JogAsync(int axis, double velocity);
    Task JogStopAsync(int axis);
    Task StopAsync(int axis);
    IAsyncEnumerable<double> StreamPositionsAsync(int axis, System.Collections.Generic.IEnumerable<double> positions, double dtSeconds, CancellationToken token);
    Task<AxisState> GetAxisStateAsync(int axis);
  }
}
