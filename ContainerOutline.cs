using System;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

// Draw all pieces into one depth-independent silhouette. Only the outer band
// is composited, so overlapping faces and the two halves of a trunk have no seams.
internal sealed class ContainerOutline : IDisposable
{
	private sealed class ModelPool : ITerrainMeshPool
	{
		public readonly List<MeshData> Parts = new();

		public void AddMeshData(MeshData mesh, int lodLevel = 1)
		{
			if (mesh != null && mesh.VerticesCount > 0 && mesh.IndicesCount > 0 && lodLevel <= 1)
				Parts.Add(mesh);
		}

		public void AddMeshData(MeshData mesh, float[] transform, int lodLevel = 1)
			=> AddMeshData(transform == null ? mesh : mesh?.Clone().MatrixTransform(transform), lodLevel);

		public void AddMeshData(MeshData mesh, ColorMapData map, int lodLevel = 1)
			=> AddMeshData(mesh, lodLevel);
	}

	private readonly Matrixf view = new();
	private readonly float[] mvp = new float[16];
	private readonly int[] viewport = new int[4], scissor = new int[4];
	private readonly float[] clear = new float[4];
	private int jointCountLoc, jointsLoc;
	private int program, framebuffer, mask, vao, width, height;
	private int passLoc, matrixLoc, tintLoc, radiusLoc;

	internal sealed class Model : IDisposable
	{
		internal readonly List<MultiTextureMeshRef> models = new();
		internal float minX, minY, minZ, maxX, maxY, maxZ;
		internal BlockEntityAnimationUtil animation;

		public void Dispose()
		{
			foreach (var model in models) model.Dispose();
			models.Clear();
			animation = null;
		}

		public void SetModel(ICoreClientAPI api, BlockEntity entity)
		{
			var pool = new ModelPool();
			var block = entity.Block;
			// An open chest may omit its terrain mesh while its lid is animated.
			// Build its rotated variant directly, without changing the live animator.
			if (entity is BlockEntityGenericTypedContainer chest && block is BlockGenericTypedContainer typed
				&& chest.type != null && block.Attributes?["shape"][chest.type].AsString() is string shape)
			{
				animation = chest.GetBehavior<BEBehaviorAnimatable>()?.animUtil;
				pool.AddMeshData(typed.GenMesh(api, chest.type, shape, api.Tesselator, new Vec3f())
					?.Rotate(0f, chest.MeshAngle, 0f));
			}
			else if (!entity.OnTesselation(pool, api.Tesselator))
			{
				pool.AddMeshData(api.TesselatorManager.GetDefaultBlockMesh(block));
			}

			minX = minY = minZ = float.MaxValue;
			maxX = maxY = maxZ = float.MinValue;
			foreach (var mesh in pool.Parts)
			{
				if (mesh.TextureIds == null || mesh.TextureIds.Length == 0 || mesh.Uv == null) continue;
				for (int i = 0; i < mesh.VerticesCount * 3; i += 3)
				{
					float x = mesh.xyz[i], y = mesh.xyz[i + 1], z = mesh.xyz[i + 2];
					minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
					minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
					minZ = Math.Min(minZ, z); maxZ = Math.Max(maxZ, z);
				}
				models.Add(api.Render.UploadMultiTextureMesh(mesh));
			}
		}
	}

	private const string Vertex = """
		#version 330 core
		layout(location=0) in vec3 position;
		layout(location=1) in vec2 texCoord;
		layout(location=5) in int jointId;
		uniform mat4 joints[32];
		uniform int jointCount;
		uniform mat4 mvp;
		uniform bool composite;
		out vec2 uv;
		void main() {
			if (composite) {
				uv = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
				gl_Position = vec4(uv * 2.0 - 1.0, 0.0, 1.0);
			} else {
				uv = texCoord;
				vec4 p = vec4(position, 1.0);
				if (jointId >= 0 && jointId < jointCount) p = joints[jointId] * p;
				gl_Position = mvp * p;
			}
		}
		""";

	private const string Fragment = """
		#version 330 core
		in vec2 uv;
		uniform sampler2D source;
		uniform bool composite;
		uniform vec3 tint;
		uniform float radius;
		layout(location=0) out vec4 result;
		void main() {
			if (!composite) {
				if (texture(source, uv).a < 0.35) discard;
				result = vec4(1.0);
				return;
			}
			if (texture(source, uv).r > 0.5) discard;
			vec2 pixel = 1.0 / vec2(textureSize(source, 0));
			float outer = 0.0;
			float edge = 0.0;
			for (int i = 0; i < 16; i++) {
				float angle = float(i) * 0.392699082;
				vec2 direction = vec2(cos(angle), sin(angle)) * pixel;
				vec2 delta = direction * radius;
				outer = max(outer, texture(source, uv + delta + direction * 1.15).r);
				edge = max(edge, texture(source, uv + delta).r);
				edge = max(edge, texture(source, uv + delta * 0.5).r);
			}
			// Composite the dark rim behind the tint, keeping the inner band intact.
			float rim = 0.8 * max(outer - edge, 0.0);
			float alpha = edge + rim;
			if (alpha <= 0.0) discard;
			result = vec4((tint * edge + vec3(0.045) * rim) / alpha, alpha);
		}
		""";

	private void Attach(ShaderType type, string code)
	{
		int shader = GL.CreateShader(type);
		try
		{
			GL.ShaderSource(shader, code);
			GL.CompileShader(shader);
			GL.GetShader(shader, ShaderParameter.CompileStatus, out int ok);
			if (ok == 0) throw new InvalidOperationException(GL.GetShaderInfoLog(shader));
			GL.AttachShader(program, shader);
		}
		finally { GL.DeleteShader(shader); }
	}

	private void BindMask(int w, int h)
	{
		if (program == 0)
		{
			program = GL.CreateProgram();
			Attach(ShaderType.VertexShader, Vertex);
			Attach(ShaderType.FragmentShader, Fragment);
			GL.LinkProgram(program);
			GL.GetProgram(program, GetProgramParameterName.LinkStatus, out int ok);
			if (ok == 0) throw new InvalidOperationException(GL.GetProgramInfoLog(program));
			jointCountLoc = GL.GetUniformLocation(program, "jointCount");
			jointsLoc = GL.GetUniformLocation(program, "joints[0]");
			passLoc = GL.GetUniformLocation(program, "composite");
			matrixLoc = GL.GetUniformLocation(program, "mvp");
			tintLoc = GL.GetUniformLocation(program, "tint");
			radiusLoc = GL.GetUniformLocation(program, "radius");
			vao = GL.GenVertexArray();
			framebuffer = GL.GenFramebuffer();
			mask = GL.GenTexture();
			GL.BindTexture(TextureTarget.Texture2D, mask);
			GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
			GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
			GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
			GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
		}

		GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, framebuffer);
		if (width == w && height == h) return;
		GL.BindTexture(TextureTarget.Texture2D, mask);
		GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.R8, w, h, 0, PixelFormat.Red, PixelType.UnsignedByte, IntPtr.Zero);
		GL.FramebufferTexture2D(FramebufferTarget.DrawFramebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, mask, 0);
		if (GL.CheckFramebufferStatus(FramebufferTarget.DrawFramebuffer) != FramebufferErrorCode.FramebufferComplete)
			throw new InvalidOperationException("Incomplete container mask framebuffer");
		width = w;
		height = h;
	}

	// Restrict the expensive neighbourhood samples to the projected model.
	private void ClipToModel(Model mesh, float radius, float margin, int originX, int originY)
	{
		float left = 1, bottom = 1, right = -1, top = -1;
		for (int i = 0; i < 8; i++)
		{
			float x = (i & 1) == 0 ? mesh.minX - margin : mesh.maxX + margin;
			float y = (i & 2) == 0 ? mesh.minY - margin : mesh.maxY + margin;
			float z = (i & 4) == 0 ? mesh.minZ - margin : mesh.maxZ + margin;
			float w = mvp[3] * x + mvp[7] * y + mvp[11] * z + mvp[15];
			if (w <= 0) return;
			float u = (mvp[0] * x + mvp[4] * y + mvp[8] * z + mvp[12]) / w;
			float v = (mvp[1] * x + mvp[5] * y + mvp[9] * z + mvp[13]) / w;
			left = Math.Min(left, u); right = Math.Max(right, u);
			bottom = Math.Min(bottom, v); top = Math.Max(top, v);
		}
		int pad = (int)Math.Ceiling(radius) + 3;
		int x0 = (int)((1 + Math.Max(-1, left)) * width * .5f) - pad;
		int y0 = (int)((1 + Math.Max(-1, bottom)) * height * .5f) - pad;
		int x1 = (int)((1 + Math.Min(1, right)) * width * .5f) + pad;
		int y1 = (int)((1 + Math.Min(1, top)) * height * .5f) + pad;
		GL.Enable(EnableCap.ScissorTest);
		GL.Scissor(originX + x0, originY + y0, x1 - x0, y1 - y0);
	}

	public bool Draw(Model mesh, ICoreClientAPI api, BlockPos pos, Vec4f color, float lineWidth)
	{
		if (mesh.models.Count == 0) return false;
		var camera = api.World.Player.Entity.CameraPos;
		view.Set(api.Render.CameraMatrixOrigin).Translate(pos.X - camera.X, pos.Y - camera.Y, pos.Z - camera.Z);
		Mat4f.Mul(mvp, api.Render.CurrentProjectionMatrix, view.Values);
		Render(mesh, api.Render, color, Math.Clamp(lineWidth * .75f, 1.5f, 6f));
		return true;
	}

	private static void DrawPart(IRenderAPI render, MultiTextureMeshRef model)
	{
		if (model == null || model.Disposed) return;
		for (int i = 0; i < model.meshrefs.Length; i++)
		{
			GL.BindTexture(TextureTarget.Texture2D, model.textureids[i]);
			render.RenderMesh(model.meshrefs[i]);
		}
	}

	private void Render(Model mesh, IRenderAPI render, Vec4f color, float radius)
	{
		GL.GetInteger(GetPName.Viewport, viewport);
		if (viewport[2] <= 0 || viewport[3] <= 0) return;
		GL.GetInteger(GetPName.ScissorBox, scissor);
		int target = GL.GetInteger(GetPName.DrawFramebufferBinding);
		int previousProgram = GL.GetInteger(GetPName.CurrentProgram);
		int previousVao = GL.GetInteger(GetPName.VertexArrayBinding);
		int active = GL.GetInteger(GetPName.ActiveTexture);
		bool depth = GL.IsEnabled(EnableCap.DepthTest), cull = GL.IsEnabled(EnableCap.CullFace);
		bool clip = GL.IsEnabled(EnableCap.ScissorTest), blend = GL.IsEnabled(EnableCap.Blend);
		int src = GL.GetInteger(GetPName.BlendSrcRgb), dst = GL.GetInteger(GetPName.BlendDstRgb);
		int srcA = GL.GetInteger(GetPName.BlendSrcAlpha), dstA = GL.GetInteger(GetPName.BlendDstAlpha);
		GL.ActiveTexture(TextureUnit.Texture0);
		int texture = GL.GetInteger(GetPName.TextureBinding2D);
		try
		{
			BindMask(viewport[2], viewport[3]);
			GL.Viewport(0, 0, width, height);
			GL.Disable(EnableCap.ScissorTest);
			GL.Disable(EnableCap.DepthTest);
			GL.Disable(EnableCap.CullFace);
			GL.Disable(EnableCap.Blend);

			GL.UseProgram(program);
			GL.Uniform1(passLoc, 0);
			GL.UniformMatrix4(matrixLoc, 1, false, mvp);
			// Borrow the game's joint-aware meshes only while the lid is moving or open.
			// The terrain variant is already rotated; these meshes are in local space.
			var animation = mesh.animation;
			var animated = animation?.renderer;
			int count = animation?.animator?.MaxJointId ?? 0;
			bool moving = animated?.ShouldRender == true && count > 0 && count <= 32
				&& animated.mtmeshrefOpaque is { Disposed: false, Initialized: true }
				&& animation.animator.Matrices?.Length >= count * 16;
			GL.Uniform1(jointCountLoc, moving ? count : 0);
			if (moving)
			{
				view.Set(render.CameraMatrixOrigin).Mul(animated.ModelMat);
				Mat4f.Mul(mvp, render.CurrentProjectionMatrix, view.Values);
				GL.UniformMatrix4(matrixLoc, 1, false, mvp);
				GL.UniformMatrix4(jointsLoc, count, false, animation.animator.Matrices);
			}

			// Clear the projected area plus a sampling gutter. The next target reuses this mask.
			float margin = moving ? 1.5f : 0f;
			ClipToModel(mesh, 2 * radius + 3, margin, 0, 0);
			GL.ClearBuffer(ClearBuffer.Color, 0, clear);
			if (moving)
			{
				DrawPart(render, animated.mtmeshrefOpaque);
				DrawPart(render, animated.mtmeshrefTransparent);
			}
			else
			{
				foreach (var model in mesh.models) DrawPart(render, model);
			}

			GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, target);
			GL.Viewport(viewport[0], viewport[1], width, height);
			ClipToModel(mesh, radius, margin, viewport[0], viewport[1]);
			GL.Enable(EnableCap.Blend);
			GL.BlendFuncSeparate(BlendingFactorSrc.SrcAlpha, BlendingFactorDest.OneMinusSrcAlpha,
				BlendingFactorSrc.One, BlendingFactorDest.OneMinusSrcAlpha);
			GL.Uniform1(passLoc, 1);
			GL.Uniform3(tintLoc, color.X, color.Y, color.Z);
			GL.Uniform1(radiusLoc, radius);
			GL.BindTexture(TextureTarget.Texture2D, mask);
			GL.BindVertexArray(vao);
			GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
		}
		finally
		{
			GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, target);
			GL.Viewport(viewport[0], viewport[1], viewport[2], viewport[3]);
			GL.Scissor(scissor[0], scissor[1], scissor[2], scissor[3]);
			GL.BlendFuncSeparate((BlendingFactorSrc)src, (BlendingFactorDest)dst, (BlendingFactorSrc)srcA, (BlendingFactorDest)dstA);
			if (clip) GL.Enable(EnableCap.ScissorTest); else GL.Disable(EnableCap.ScissorTest);
			if (blend) GL.Enable(EnableCap.Blend); else GL.Disable(EnableCap.Blend);
			if (cull) GL.Enable(EnableCap.CullFace);
			if (depth) GL.Enable(EnableCap.DepthTest);
			GL.BindVertexArray(previousVao);
			GL.BindTexture(TextureTarget.Texture2D, texture);
			GL.ActiveTexture((TextureUnit)active);
			GL.UseProgram(previousProgram);
		}
	}

	public void Dispose()
	{
		if (program == 0) return;
		GL.DeleteVertexArray(vao);
		GL.DeleteFramebuffer(framebuffer);
		GL.DeleteTexture(mask);
		GL.DeleteProgram(program);
		program = 0;
	}
}
