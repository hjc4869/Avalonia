using System;
using System.Diagnostics;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Wayland.Server.Persistent;

namespace Avalonia.Wayland;

partial class WindowBaseImpl
{
    partial class Sink
    {
        private WaylandScrollInertia? _scrollInertia;
        // The phase of the next generated inertia event, None until the touchpad scroll ends with inertia
        private RawPointerGesturePhase _scrollInertiaPhase;
        private Point _scrollInertiaPosition;
        private RawInputModifiers _scrollInertiaModifiers;

        void IWSurfaceEventSink.OnPointerEnter(ulong timestamp, uint serial, Point position)
        {
            StopScrollInertia(timestamp);
            if (InputRoot is null)
                return;
            ScheduleInput(new RawPointerEventArgs(Mouse, timestamp, InputRoot,
                RawPointerEventType.Move, position, RawInputModifiers.None));
        }

        void IWSurfaceEventSink.OnPointerLeave(uint serial)
        {
            StopScrollInertia(0);
            if (InputRoot is null)
                return;
            ScheduleInput(new RawPointerEventArgs(Mouse, 0, InputRoot,
                RawPointerEventType.LeaveWindow, new Point(), RawInputModifiers.None));
        }

        void IWSurfaceEventSink.OnPointerMotion(ulong timestamp, Point position, RawInputModifiers modifiers)
        {
            if (_scrollInertia?.IsActive == true)
                StopScrollInertia(timestamp);
            if (InputRoot is null)
                return;
            ScheduleInput(new RawPointerEventArgs(Mouse, timestamp, InputRoot,
                RawPointerEventType.Move, position, modifiers));
        }

        void IWSurfaceEventSink.OnPointerButton(ulong timestamp, uint serial, RawPointerEventType type,
            RawInputModifiers modifiers, Point position, object? platformCookie)
        {
            StopScrollInertia(timestamp);
            if (InputRoot is null)
                return;
            ScheduleInput(new RawPointerEventArgs(Mouse, timestamp, InputRoot,
                type, position, modifiers) { PlatformInputEventCookie = platformCookie });
        }

        void IWSurfaceEventSink.OnPointerAxis(ulong timestamp, Vector delta,
            PointerWheelPlatformDeltaInfo platformDeltaInfo, RawInputModifiers modifiers, Point position,
            RawPointerGesturePhase phase)
        {
            if (InputRoot is null)
                return;

            if (phase is RawPointerGesturePhase.None or RawPointerGesturePhase.Started
                or RawPointerGesturePhase.Canceled)
                StopScrollInertia(timestamp);
            if (phase == RawPointerGesturePhase.Started)
            {
                _scrollInertia = new WaylandScrollInertia();
                _scrollInertia.Start(timestamp);
            }

            _scrollInertia?.AddDelta(timestamp, delta);
            ScheduleInput(new RawMouseWheelEventArgs(Mouse, timestamp, InputRoot,
                position, delta, modifiers)
            {
                PlatformDeltaInfo = platformDeltaInfo,
                Phase = phase
            });

            if (phase == RawPointerGesturePhase.Completed)
                StartScrollInertia(timestamp, modifiers, position);
        }

        private void StartScrollInertia(ulong timestamp, RawInputModifiers modifiers, Point position)
        {
            var inertia = _scrollInertia;
            if (inertia?.End(timestamp) != true)
            {
                _scrollInertia = null;
                return;
            }

            var clock = Stopwatch.StartNew();
            _scrollInertiaPhase = RawPointerGesturePhase.Started;
            _scrollInertiaPosition = position;
            _scrollInertiaModifiers = modifiers;
            MediaContext.Instance.RequestAnimationFrame(OnAnimationFrame);

            void OnAnimationFrame(TimeSpan frameTime)
            {
                Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (_scrollInertia != inertia || IsDisposed || InputRoot is null)
                        return;

                    var frameTimestamp = timestamp + (ulong)clock.Elapsed.TotalMilliseconds;
                    if (!Parent.IsEnabled)
                    {
                        StopScrollInertia(frameTimestamp);
                        return;
                    }

                    var delta = inertia.GetDelta(clock.Elapsed);
                    var args = CreateScrollInertiaArgs(frameTimestamp, delta, _scrollInertiaPhase);
                    _scrollInertiaPhase = RawPointerGesturePhase.Updated;
                    DispatchInput(args);

                    if (_scrollInertia != inertia)
                        return;

                    if (!args.Handled)
                        StopScrollInertia(frameTimestamp);
                    else if (!inertia.IsActive)
                        StopScrollInertia(frameTimestamp, RawPointerGesturePhase.Completed);
                    else
                        MediaContext.Instance.RequestAnimationFrame(OnAnimationFrame);
                }, DispatcherPriority.Input);
            }
        }

        /// <summary>
        /// Stops the scroll inertia, and ends its gesture once it has raised inertial events.
        /// </summary>
        private void StopScrollInertia(ulong timestamp, RawPointerGesturePhase phase = RawPointerGesturePhase.Canceled)
        {
            var hasStarted = _scrollInertia != null && _scrollInertiaPhase == RawPointerGesturePhase.Updated;
            _scrollInertia = null;
            _scrollInertiaPhase = RawPointerGesturePhase.None;
            if (hasStarted && !IsDisposed && InputRoot != null)
                ScheduleInput(CreateScrollInertiaArgs(timestamp, default, phase));
        }

        private RawMouseWheelEventArgs CreateScrollInertiaArgs(ulong timestamp, Vector delta,
            RawPointerGesturePhase phase) =>
            new(Mouse, timestamp, InputRoot!, _scrollInertiaPosition, delta, _scrollInertiaModifiers)
            {
                // Generated here, not reported by the compositor
                PlatformDeltaInfo = new PointerWheelPlatformDeltaInfo(KnownPointerWheelPlatformDeltaFormats.Wayland,
                    default, PointerWheelPlatformDeltaUnit.None),
                Phase = phase,
                IsInertial = true
            };

        void IWSurfaceEventSink.OnPointerGesture(ulong timestamp, RawPointerEventType type, Vector delta,
            RawInputModifiers modifiers, Point position, RawPointerGesturePhase phase)
        {
            StopScrollInertia(timestamp);
            if (InputRoot is null)
                return;
            ScheduleInput(new RawPointerGestureEventArgs(Mouse, timestamp, InputRoot,
                type, position, delta, modifiers) { Phase = phase });
        }

        void IWSurfaceEventSink.OnTouchDown(ulong timestamp, int touchId, Point position, object? platformCookie)
        {
            StopScrollInertia(timestamp);
            if (InputRoot is null)
                return;
            ScheduleInput(new RawTouchEventArgs(Touch, timestamp, InputRoot,
                    RawPointerEventType.TouchBegin, position, RawInputModifiers.None, touchId)
                { PlatformInputEventCookie = platformCookie });
        }

        void IWSurfaceEventSink.OnTouchMove(ulong timestamp, int touchId, Point position)
        {
            if (InputRoot is null)
                return;
            ScheduleInput(new RawTouchEventArgs(Touch, timestamp, InputRoot,
                RawPointerEventType.TouchUpdate, position, RawInputModifiers.None, touchId));
        }

        void IWSurfaceEventSink.OnTouchUp(ulong timestamp, int touchId, Point position)
        {
            if (InputRoot is null)
                return;
            ScheduleInput(new RawTouchEventArgs(Touch, timestamp, InputRoot,
                RawPointerEventType.TouchEnd, position, RawInputModifiers.None, touchId));
        }

        void IWSurfaceEventSink.OnTouchCancel(int touchId, Point position)
        {
            if (InputRoot is null)
                return;
            ScheduleInput(new RawTouchEventArgs(Touch, 0, InputRoot,
                RawPointerEventType.TouchCancel, position, RawInputModifiers.None, touchId));
        }
    }
}
