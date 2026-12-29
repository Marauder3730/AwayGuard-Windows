using System;

namespace AwayGuard
{
    internal enum Phase { Home = 0, Guard = 10, Warn = 11, Photo = 12, Locking = 13, Locked = 14, Retry = 15, Verifying = 16 }

    // The shield reports a count of deliberate gestures, never key contents or pointer travel.
    internal sealed class Flow
    {
        internal const int SettleMs = 1000, BufferMs = 3000, WarnMs = 10000, PhotoMs = 2500, VerifyMs = 60000;
        internal Phase State { get; private set; }
        internal long Since { get; private set; }
        internal bool WithPhoto { get; private set; }
        internal bool LockOnce { get; private set; }
        internal bool Repeated { get; private set; }
        internal long DeadlineAt { get; private set; }
        private uint stamp;
        private long resumeWarning;
        private readonly int session;
        internal Flow(int sessionId) { session = sessionId; }

        private void Change(Phase next, long now)
        {
            State = next;
            Since = now;
        }

        internal void Arm(long now, uint input, bool photo, bool lockOnce=false)
        {
            if (State != Phase.Home) return;
            WithPhoto = photo;
            LockOnce = lockOnce;
            Repeated = false;
            stamp = input;
            Change(Phase.Guard, now);
        }

        internal void Poll(long now, uint input)
        {
            bool changed = input != stamp;
            stamp = input;
            long elapsed = now - Since;
            switch (State)
            {
                case Phase.Guard:
                    if (changed && elapsed >= SettleMs)
                    {
                        DeadlineAt = now + WarnMs;
                        Change(Phase.Warn, now);
                    }
                    break;
                case Phase.Warn:
                    if (elapsed >= WarnMs && LockOnce) Change(Phase.Locking, now);
                    else if (elapsed >= WarnMs && !changed) Change(Phase.Guard, now - SettleMs);
                    else if (changed && elapsed >= BufferMs)
                    {
                        Repeated = true;
                        DeadlineAt = LockOnce ? Math.Min(DeadlineAt, now + PhotoMs) : now + PhotoMs;
                        Change(WithPhoto && DeadlineAt - now >= 400 ? Phase.Photo : Phase.Locking, now);
                    }
                    break;
                case Phase.Verifying:
                    if (elapsed >= VerifyMs) Change(Phase.Locking,now);
                    break;
                case Phase.Photo:
                    if (now >= DeadlineAt) Change(Phase.Locking, now);
                    break;
                case Phase.Locking:
                    if (elapsed >= 3500) Change(Phase.Retry, now);
                    break;
                case Phase.Retry:
                    if (elapsed >= 5000) Change(Phase.Locking, now);
                    break;
            }
        }

        internal bool VerifyOwner(long now)
        {
            if (State != Phase.Guard && State != Phase.Warn) return false;
            resumeWarning = State==Phase.Warn && LockOnce ? Since : -1;
            Change(Phase.Verifying, now);
            return true;
        }

        internal void FinishVerification(long now, uint count, bool verified)
        {
            if (State != Phase.Verifying) return;
            stamp = count;
            if (now-Since >= VerifyMs) Change(Phase.Locking,now);
            else if(verified) Change(Phase.Home, now);
            else if(resumeWarning<0) Change(Phase.Guard, now);
            else if(now>=DeadlineAt) Change(Phase.Locking,now);
            else Change(Phase.Warn,resumeWarning);
        }

        internal void RequestLock(long now)
        {
            if (State == Phase.Guard || State == Phase.Warn || State == Phase.Photo || State == Phase.Retry || State == Phase.Verifying)
                Change(Phase.Locking, now);
        }

        internal void Notify(long now, int sessionId, bool locked)
        {
            if (sessionId != session || State == Phase.Home) return;
            if (locked) Change(Phase.Locked, now);
            else if (State == Phase.Locked) Change(Phase.Home, now);
        }
    }
}
