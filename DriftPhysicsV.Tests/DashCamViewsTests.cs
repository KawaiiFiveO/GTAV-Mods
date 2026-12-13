using Xunit;

namespace DriftPhysics.Tests
{
    public class DashCamViewsTests
    {
        [Fact]
        public void ListedShotsCountWhileCarCameraShows()
        {
            DashCamViews views = DashCamViews.Parse("DashCam, doorcam");
            Assert.True(views.Shows(true, CarShot.DashCam));
            Assert.True(views.Shows(true, CarShot.DoorCam));
            Assert.False(views.Shows(true, CarShot.PoleCam));
            Assert.False(views.Shows(false, CarShot.DashCam));
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("Nothing, 3")]
        [InlineData("DashCam")]
        public void DashCamAloneByDefault(string text)
        {
            DashCamViews views = DashCamViews.Parse(text);
            Assert.True(views.Shows(true, CarShot.DashCam));
            Assert.False(views.Shows(true, CarShot.DoorCam));
            Assert.False(views.Shows(false, CarShot.DashCam));
        }

        [Fact]
        public void CarCameraTakesEveryShotAndAllEveryView()
        {
            DashCamViews car = DashCamViews.Parse("CarCamera");
            Assert.True(car.Shows(true, CarShot.Chase));
            Assert.False(car.Shows(false, CarShot.Chase));
            DashCamViews all = DashCamViews.Parse("all");
            Assert.True(all.Shows(false, CarShot.Free));
        }
    }
}
