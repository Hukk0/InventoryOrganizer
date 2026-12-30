using System;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Vintagestory.GameContent;

public class BlockHighlight : IRenderer, IDisposable
{
	private readonly ICoreClientAPI api;

	private readonly WireframeCube wireframe;

	private BlockEntity entity;

	private Cuboidf[] boxes;

	private readonly ContainerOutline outline = new ContainerOutline();

	private readonly ContainerOutline.Model model = new();

	private bool prepareModel;

	private bool failed;

	private int rgb = 0xffffff;

	private Vec4f color = ContainerColors.Tint(0xffffff);

	public double RenderOrder => 0.91;

	public int RenderRange => 24;

	public BlockHighlight(ICoreClientAPI api)
	{
		this.api = api;
		wireframe = WireframeCube.CreateUnitCube(api, -1);
	}

	public void SetTarget(BlockEntity target, int tint)
	{
		if (rgb != tint)
		{
			rgb = tint;
			color = ContainerColors.Tint(tint);
		}
		if (entity != target)
		{
			model.Dispose();
			prepareModel = target != null;
			boxes = null;
			if (target == null)
			{
				api.Event.UnregisterRenderer(this, EnumRenderStage.AfterFinalComposition);
			}
			else if (entity == null)
			{
				api.Event.RegisterRenderer(this, EnumRenderStage.AfterFinalComposition);
			}
			entity = target;
		}
	}

	// Use the game's multiblock layout, including the mirrored selection box of a trunk's second half.
	internal static Cuboidf[] OutlineBoxes(IBlockAccessor accessor, Block block, BlockPos pos)
	{
		if (block == null) return null;
		var multi = block.GetBehavior<BlockBehaviorMultiblock>();
		if (multi == null) return block.GetSelectionBoxes(accessor, pos);

		Cuboidf bounds = null;
		multi.IterateOverEach(pos, part =>
		{
			Block piece = block;
			if (!part.Equals(pos))
			{
				if (accessor.GetBlock(part) is not BlockMultiblock mb || mb.OffsetInv == null ||
					!part.AddCopy(mb.OffsetInv).Equals(pos)) return true;
				piece = mb;
			}
			var parts = piece.GetSelectionBoxes(accessor, part);
			if (parts == null) return true;
			foreach (var box in parts)
			{
				var b = box.OffsetCopy(part.X - pos.X, part.Y - pos.Y, part.Z - pos.Z);
				if (bounds == null) bounds = b;
				else
				{
					bounds.X1 = Math.Min(bounds.X1, b.X1);
					bounds.Y1 = Math.Min(bounds.Y1, b.Y1);
					bounds.Z1 = Math.Min(bounds.Z1, b.Z1);
					bounds.X2 = Math.Max(bounds.X2, b.X2);
					bounds.Y2 = Math.Max(bounds.Y2, b.Y2);
					bounds.Z2 = Math.Max(bounds.Z2, b.Z2);
				}
			}
			return true;
		});
		return bounds == null ? block.GetSelectionBoxes(accessor, pos) : new[] { bounds };
	}

	public void Dispose()
	{
		SetTarget(null, 0xffffff);
		outline.Dispose();
		wireframe.Dispose();
	}

	public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
	{
		if (entity == null)
		{
			return;
		}
		BlockPos pos = entity.Pos;
		float lineWidth = 3.2f * ClientSettings.Wireframethickness;
		if (prepareModel && !failed)
		{
			prepareModel = false;
			try
			{
				model.SetModel(api, entity);
			}
			catch (Exception ex)
			{
				model.Dispose();
				api.Logger.Warning("[Inventory Organizer] Cannot outline {0}: {1}", entity.Block?.Code, ex);
			}
		}
		if (!failed)
		{
			try
			{
				if (outline.Draw(model, api, pos, color, lineWidth))
				{
					return;
				}
			}
			catch (Exception ex2)
			{
				failed = true;
				api.Logger.Warning("[Inventory Organizer] Model outline unavailable: {0}", ex2);
			}
		}
		if (boxes == null)
		{
			boxes = OutlineBoxes(api.World.BlockAccessor, entity.Block, pos) ?? Array.Empty<Cuboidf>();
		}
		if (boxes.Length == 0)
		{
			return;
		}
		DepthFunction integer = (DepthFunction)GL.GetInteger(GetPName.DepthFunc);
		try
		{
			GL.DepthFunc(DepthFunction.Always);
			Cuboidf[] array = boxes;
			foreach (Cuboidf cuboidf in array)
			{
				wireframe.Render(api, (double)pos.X + (double)cuboidf.X1, (double)pos.Y + (double)cuboidf.Y1, (double)pos.Z + (double)cuboidf.Z1, cuboidf.XSize, cuboidf.YSize, cuboidf.ZSize, lineWidth, color);
			}
		}
		finally
		{
			GL.DepthFunc(integer);
		}
	}
}
