// DeviceHeadingService.cs
//
// Small platform wrapper for magnetic-heading updates used by the mobile map.

using System;

#if IOS
using CoreLocation;
#endif

namespace AvPurplePen
{
    /// <summary>
    /// Provides device magnetic heading readings when the platform supports them.
    /// </summary>
    internal sealed class DeviceHeadingService : IDisposable
    {
        private double? magneticHeadingDegrees;

#if IOS
        private CLLocationManager? locationManager;
        private HeadingDelegate? headingDelegate;
#endif

        /// <summary>
        /// Raised after the magnetic heading changes.
        /// </summary>
        public event EventHandler? HeadingChanged;

        /// <summary>
        /// Gets the last magnetic heading in degrees clockwise from magnetic north.
        /// </summary>
        public double? MagneticHeadingDegrees
        {
            get { return magneticHeadingDegrees; }
        }

        /// <summary>
        /// Gets whether the current platform can provide magnetic heading data.
        /// </summary>
        public bool IsAvailable
        {
            get {
#if IOS
                return CLLocationManager.HeadingAvailable;
#else
                return false;
#endif
            }
        }

        /// <summary>
        /// Starts heading updates if the platform supports them.
        /// </summary>
        public void Start()
        {
#if IOS
            if (!CLLocationManager.HeadingAvailable) {
                return;
            }

            if (locationManager == null) {
                locationManager = new CLLocationManager();
                headingDelegate = new HeadingDelegate(this);
                locationManager.Delegate = headingDelegate;
                locationManager.HeadingFilter = 1.0;
            }

            locationManager.StartUpdatingHeading();
#endif
        }

        /// <summary>
        /// Stops heading updates.
        /// </summary>
        public void Stop()
        {
#if IOS
            locationManager?.StopUpdatingHeading();
#endif
        }

        /// <summary>
        /// Releases platform heading resources.
        /// </summary>
        public void Dispose()
        {
            Stop();

#if IOS
            if (locationManager != null) {
                locationManager.Delegate = null!;
                locationManager.Dispose();
                locationManager = null;
            }

            headingDelegate?.Dispose();
            headingDelegate = null;
#endif
        }

        /// <summary>
        /// Stores a new magnetic heading and notifies listeners when it changes.
        /// </summary>
        /// <param name="headingDegrees">The heading in degrees clockwise from magnetic north.</param>
        private void SetMagneticHeading(double headingDegrees)
        {
            headingDegrees %= 360.0;
            if (headingDegrees < 0) {
                headingDegrees += 360.0;
            }

            if (!magneticHeadingDegrees.HasValue ||
                Math.Abs(magneticHeadingDegrees.Value - headingDegrees) > 0.5) {
                magneticHeadingDegrees = headingDegrees;
                HeadingChanged?.Invoke(this, EventArgs.Empty);
            }
        }

#if IOS
        /// <summary>
        /// Receives CoreLocation heading callbacks.
        /// </summary>
        private sealed class HeadingDelegate : CLLocationManagerDelegate
        {
            private readonly DeviceHeadingService owner;

            /// <summary>
            /// Creates a delegate for the given heading service.
            /// </summary>
            /// <param name="owner">The owning heading service.</param>
            public HeadingDelegate(DeviceHeadingService owner)
            {
                this.owner = owner;
            }

            /// <summary>
            /// Handles new heading data from CoreLocation.
            /// </summary>
            /// <param name="manager">The location manager.</param>
            /// <param name="newHeading">The new heading sample.</param>
            public override void UpdatedHeading(CLLocationManager manager, CLHeading newHeading)
            {
                if (newHeading.HeadingAccuracy < 0) {
                    return;
                }

                owner.SetMagneticHeading(newHeading.MagneticHeading);
            }

            /// <summary>
            /// Allows iOS to show the compass calibration UI when needed.
            /// </summary>
            /// <param name="manager">The location manager.</param>
            /// <returns>True to allow calibration UI.</returns>
            public override bool ShouldDisplayHeadingCalibration(CLLocationManager manager)
            {
                return true;
            }
        }
#endif
    }
}
