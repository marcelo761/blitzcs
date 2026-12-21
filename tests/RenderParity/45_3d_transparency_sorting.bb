Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 20, 20, 30
qFar = CreateCube()
PositionEntity qFar, -0.4, 0, 7.0
ScaleEntity qFar, 1.5, 1.5, 0.05
EntityFX qFar, 1
EntityColor qFar, 255, 40, 40
EntityAlpha qFar, 0.5
qNear = CreateCube()
PositionEntity qNear, 0.4, 0, 4.5
ScaleEntity qNear, 1.5, 1.5, 0.05
EntityFX qNear, 1
EntityColor qNear, 40, 120, 255
EntityAlpha qNear, 0.5
qTop = CreateCube()
PositionEntity qTop, 0, 0.7, 9.0
ScaleEntity qTop, 0.8, 0.5, 0.05
EntityFX qTop, 1
EntityColor qTop, 60, 255, 80
EntityOrder qTop, -10
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
