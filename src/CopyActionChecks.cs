// Synthetic helper completion only. No device request or installation is run.
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

partial class Dashboard {
    static void FinishCopyCheck(Task task){
        var until=DateTime.UtcNow.AddSeconds(5);
        while(!task.IsCompleted && DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(1);}
        if(!task.IsCompleted)throw new TimeoutException("Mock copy helper did not finish.");
        task.Wait();
    }
    internal void CheckCopyLifecycle(Device target,Action<bool,string> check){
        if(!preview || !target.CanCopy)throw new InvalidOperationException();
        int helpers=0,refreshes=0;bool enabled=false;
        using(var release=new ManualResetEvent(false)){
            Func<bool,Task<int>> helper=enable=>{
                helpers++;enabled=enable;
                return Task.Run(()=>{if(!release.WaitOne(5000))throw new TimeoutException("Mock copy helper timed out.");return 0;});
            };
            var pending=QueueCopyRequest(helper,()=>{refreshes++;DisplayDevice(target);});
            try{
                check(helpers==1 && enabled && installing && !copyTest.Enabled && !install.Enabled && !test.Enabled && !pending.IsCompleted,
                    "Pending 2D request disables conflicting driver actions");
                var overlap=QueueCopyRequest(helper,()=>refreshes++);
                check(overlap.IsCompleted && helpers==1 && refreshes==0,
                    "Pending 2D request rejects a second helper");
            }finally{release.Set();FinishCopyCheck(pending);}
            check(!installing && copyTest.Enabled && refreshes==1,
                "Completed 2D request refreshes once and restores actions");
        }
        using(var closing=new Dashboard(true))using(var release=new ManualResetEvent(false)){
            closing.DisplayDevice(target);refreshes=0;int updates=0;
            closing.result.TextChanged+=delegate{updates++;};closing.notice.TextChanged+=delegate{updates++;};
            closing.copyTest.EnabledChanged+=delegate{updates++;};closing.install.EnabledChanged+=delegate{updates++;};
            var pending=closing.QueueCopyRequest(enable=>Task.Run(()=>{
                if(!release.WaitOne(5000))throw new TimeoutException("Mock copy helper timed out.");return 0;
            }),()=>refreshes++);
            closing.Dispose();updates=0;release.Set();FinishCopyCheck(pending);
            check(refreshes==0 && updates==0 && !closing.installing,
                "Closed panel ignores late 2D helper completion");
        }
    }
}
