state=WriteFile("state.txt")
WriteLine state,"startup"
CloseFile state
Graphics3D 320,240,32,2
SetBuffer BackBuffer()
ClsColor 32,64,128
Cls
state=OpenFile("state.txt")
SeekFile state,FileSize("state.txt")
WriteLine state,"save="+SaveBuffer(BackBuffer(),"frame.bmp")
ClsColor 0,0,0
Cls
WriteLine state,"load="+LoadBuffer(BackBuffer(),"frame.bmp")
WriteLine state,"pixel="+(ReadPixel(10,10,BackBuffer()) And $FFFFFF)

terrain=CreateTerrain(4)
ModifyTerrain terrain,1,1,0.5
PositionEntity terrain,10,20,30
WriteLine state,"terrain-size="+TerrainSize(terrain)
WriteLine state,"terrain-height="+Int(1000*TerrainHeight(terrain,1,1))
WriteLine state,"terrain-x="+Int(1000*TerrainX(terrain,11,24,31))
WriteLine state,"terrain-y="+Int(1000*TerrainY(terrain,11,24,31))
WriteLine state,"terrain-z="+Int(1000*TerrainZ(terrain,11,24,31))

CloseFile state
End
