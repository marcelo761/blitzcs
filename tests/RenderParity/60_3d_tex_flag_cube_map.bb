Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 15, 20, 32
t = CreateTexture(32, 32, 1 Or 128)
SetCubeFace t, 0 : SetBuffer TextureBuffer(t) : ClsColor 255, 0, 0 : Cls
SetCubeFace t, 1 : SetBuffer TextureBuffer(t) : ClsColor 0, 255, 0 : Cls
SetCubeFace t, 2 : SetBuffer TextureBuffer(t) : ClsColor 0, 0, 255 : Cls
SetCubeFace t, 3 : SetBuffer TextureBuffer(t) : ClsColor 255, 255, 0 : Cls
SetCubeFace t, 4 : SetBuffer TextureBuffer(t) : ClsColor 255, 0, 255 : Cls
SetCubeFace t, 5 : SetBuffer TextureBuffer(t) : ClsColor 0, 255, 255 : Cls
SetBuffer BackBuffer()
SetCubeMode t, 2
s = CreateSphere(20)
PositionEntity s, 0, 0, 3.8
EntityFX s, 1
EntityTexture s, t
FreeTexture t
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
