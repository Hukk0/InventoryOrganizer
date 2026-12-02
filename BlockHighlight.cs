using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

public class BlockHighlight : IRenderer, IDisposable
{
	private readonly ICoreClientAPI api;

	private readonly ClientMain game;

	private readonly WireframeCube wireframe;

	private BlockEntity entity;

	private bool registered;

	public BlockEntity Entity
	{
		get
		{
			return entity;
		}
		set
		{
			entity = value;
			if (value == null)
			{
				Unregister();
			}
			else if (!registered)
			{
				Register();
			}
		}
	}

	public double RenderOrder => 0.91;

	public int RenderRange => 24;

	public BlockHighlight(ICoreClientAPI api)
	{
		this.api = api;
		game = api.World as ClientMain;
		wireframe = WireframeCube.CreateUnitCube(api, -1);
	}

	private void Register()
	{
		api.Event.RegisterRenderer(this, EnumRenderStage.AfterFinalComposition);
		registered = true;
	}

	private void Unregister()
	{
		api.Event.UnregisterRenderer(this, EnumRenderStage.AfterFinalComposition);
		registered = false;
	}

	public void Dispose()
	{
		entity = null;
		Unregister();
		wireframe.Dispose();
	}

	public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
	{
		if (entity == null)
		{
			return;
		}
		BlockPos pos = entity.Pos;
		float lineWidth = 1.6f * ClientSettings.Wireframethickness;
		Block block = entity.Block;
		Vec4f color = new Vec4f(0f, 0.8f, 0.8f, 0.6f);
		Cuboidf[] selectionBoxes = block.GetSelectionBoxes(game.BlockAccessor, pos);
		if (selectionBoxes != null && selectionBoxes.Length != 0)
		{
			Cuboidf[] array = selectionBoxes;
			Cuboidf[] array2 = array;
			foreach (Cuboidf cuboidf in array2)
			{
				float xSize = cuboidf.XSize;
				float ySize = cuboidf.YSize;
				float zSize = cuboidf.ZSize;
				double posx = (float)pos.X + cuboidf.X1;
				double posy = (float)pos.Y + cuboidf.Y1;
				double posz = (float)pos.Z + cuboidf.Z1;
				wireframe.Render(api, posx, posy, posz, xSize, ySize, zSize, lineWidth, color);
			}
		}
	}
}
