using System;

namespace AwayGuard
{
    internal sealed class AmbiguousCameraException : InvalidOperationException { }

    internal static class CameraPolicy
    {
        // One item per color device, not per video stream. Only an unambiguous
        // choice is allowed. Do not silently switch to another camera on errors.
        internal static int Choose(bool[] front)
        {
            if(front.Length==0) return -1;
            if(front.Length==1) return 0;
            int index=-1;
            for(int i=0;i<front.Length;i++)
            {
                if(!front[i]) continue;
                if(index>=0) throw new AmbiguousCameraException();
                index=i;
            }
            if(index<0) throw new AmbiguousCameraException();
            return index;
        }
    }
}
