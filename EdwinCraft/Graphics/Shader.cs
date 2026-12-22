using System;
using System.IO;
using System.Numerics;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics
{
    /// <summary>Compiles and links OpenGL shaders and provides uniform access.</summary>
    public class Shader : IDisposable
    {
        private uint _handle;
        private GL _gl;
        private readonly Dictionary<string, int> _uniformLocations = new(StringComparer.Ordinal);

        private readonly IReadOnlyList<string> _defines;

        /// <param name="defines">Preprocessor symbols defined after each source's #version line.</param>
        public Shader(GL gl, string vertexPath, string fragmentPath, IReadOnlyList<string>? defines = null)
        {
            _gl = gl;
            _defines = defines ?? [];

            Link(LoadShader(ShaderType.VertexShader, vertexPath), LoadShader(ShaderType.FragmentShader, fragmentPath));
        }

        /// <summary>A compute program.</summary>
        public Shader(GL gl, string computePath)
        {
            _gl = gl;
            _defines = [];
            Link(LoadShader(ShaderType.ComputeShader, computePath));
        }

        private void Link(params ReadOnlySpan<uint> stages)
        {
            _handle = _gl.CreateProgram();
            foreach (uint stage in stages) _gl.AttachShader(_handle, stage);
            _gl.LinkProgram(_handle);
            _gl.GetProgram(_handle, GLEnum.LinkStatus, out var status);
            if (status == 0)
            {
                throw new Exception($"Program failed to link with error: {_gl.GetProgramInfoLog(_handle)}");
            }
            foreach (uint stage in stages)
            {
                _gl.DetachShader(_handle, stage);
                _gl.DeleteShader(stage);
            }
        }

        public void Use()
        {
            _gl.UseProgram(_handle);
        }

        /// <summary>Sets an integer uniform, throwing when the uniform is missing.</summary>
        public void SetUniform(string name, int value)
        {
            int location = GetUniformLocation(name);
            if (location == -1)
            {
                throw new Exception($"{name} uniform not found on shader.");
            }
            _gl.Uniform1(location, value);
        }

        /// <summary>Sets a float uniform, throwing when the uniform is missing.</summary>
        public void SetUniform(string name, float value)
        {
            int location = GetUniformLocation(name);
            if (location == -1)
            {
                throw new Exception($"{name} uniform not found on shader.");
            }
            _gl.Uniform1(location, value);
        }
        
        public unsafe void SetUniform(string name, Matrix4x4 value)
        {
            int location = GetUniformLocation(name);
            if (location == -1)
            {
                return;
            }
            
            _gl.UniformMatrix4(location, 1, false, (float*) &value);
        }
        
        /// <summary>Sets a mat4 array uniform from its first element; ignored when the shader has no such uniform.</summary>
        public unsafe void SetUniform(string name, ReadOnlySpan<Matrix4x4> values)
        {
            int location = GetUniformLocation(name);
            if (location == -1 || values.IsEmpty)
            {
                return;
            }

            fixed (Matrix4x4* data = values)
                _gl.UniformMatrix4(location, (uint)values.Length, false, (float*)data);
        }

        /// <summary>Sets a four-component vector; ignores uniforms the program does not have.</summary>
        public void SetUniform(string name, Vector4 value)
        {
            int location = GetUniformLocation(name);
            if (location != -1) _gl.Uniform4(location, value.X, value.Y, value.Z, value.W);
        }

        /// <summary>Sets a vec4 array uniform from its first element; ignored when the shader has no such uniform.</summary>
        public unsafe void SetUniform(string name, ReadOnlySpan<Vector4> values)
        {
            int location = GetUniformLocation(name);
            if (location == -1 || values.IsEmpty)
            {
                return;
            }

            fixed (Vector4* data = values)
                _gl.Uniform4(location, (uint)values.Length, (float*)data);
        }

        /// <summary>Sets a float array uniform from its first element; ignored when the shader has no such uniform.</summary>
        public unsafe void SetUniform(string name, ReadOnlySpan<float> values)
        {
            int location = GetUniformLocation(name);
            if (location == -1 || values.IsEmpty) return;
            fixed (float* data = values)
                _gl.Uniform1(location, (uint)values.Length, data);
        }

        /// <summary>Sets an ivec4 array uniform (four ints per element); ignored when the shader has no such uniform.</summary>
        public unsafe void SetUniform4(string name, ReadOnlySpan<int> values)
        {
            int location = GetUniformLocation(name);
            if (location == -1 || values.IsEmpty)
            {
                return;
            }

            fixed (int* data = values)
                _gl.Uniform4(location, (uint)values.Length / 4, data);
        }

        public unsafe void SetUniform(string name, Vector3 value)
        {
            int location = GetUniformLocation(name);
            if (location == -1)
            {
                return;
            }
            _gl.Uniform3(location, value.X, value.Y, value.Z);
        }

        public void SetUniform(string name, int x, int y)
        {
            int location = GetUniformLocation(name);
            if (location == -1)
            {
                return;
            }
            _gl.Uniform2(location, x, y);
        }

        public void SetUniform(string name, int x, int y, int z)
        {
            int location = GetUniformLocation(name);
            if (location == -1)
            {
                return;
            }
            _gl.Uniform3(location, x, y, z);
        }

        public void SetUniform(string name, Vector2 value)
        {
            int location = GetUniformLocation(name);
            if (location == -1)
            {
                return;
            }
            _gl.Uniform2(location, value.X, value.Y);
        }

        public unsafe void SetUniform(string name, bool value)
        {
            int location = GetUniformLocation(name);
            if (location == -1)
            {
                return;
            }
            _gl.Uniform1(location, value ? 1 : 0);
        }

        public void Dispose()
        {
            _gl.DeleteProgram(_handle);
        }

        private int GetUniformLocation(string name)
        {
            if (_uniformLocations.TryGetValue(name, out int location))
                return location;

            location = _gl.GetUniformLocation(_handle, name);
            _uniformLocations.Add(name, location);
            return location;
        }

        /// <summary>Inserts <c>#define</c> lines after the first line (the #version directive).</summary>
        internal static string InsertDefines(string source, IReadOnlyList<string> defines)
        {
            if (defines.Count == 0) return source;
            int lineEnd = source.IndexOf('\n');
            string header = lineEnd < 0 ? source + "\n" : source[..(lineEnd + 1)];
            string rest = lineEnd < 0 ? "" : source[(lineEnd + 1)..];
            return header + string.Concat(defines.Select(d => $"#define {d}\n")) + rest;
        }

        /// <summary>
        /// The source with every <c>#include "file"</c> line replaced by that file from the same folder. An included
        /// file has no #version line and includes nothing itself.
        /// </summary>
        internal static string ReadSource(string path)
        {
            string source = File.ReadAllText(path);
            if (!source.Contains(IncludeStart, StringComparison.Ordinal)) return source;
            string folder = Path.GetDirectoryName(path) ?? "";
            return string.Join('\n', source.Split('\n').Select(line => line.StartsWith(IncludeStart, StringComparison.Ordinal)
                ? File.ReadAllText(Path.Combine(folder, line[IncludeStart.Length..].TrimEnd().TrimEnd('"')))
                : line));
        }

        private const string IncludeStart = "#include \"";

        private uint LoadShader(ShaderType type, string path)
        {
            string src = InsertDefines(ReadSource(path), _defines);
            uint handle = _gl.CreateShader(type);
            _gl.ShaderSource(handle, src);
            _gl.CompileShader(handle);
            string infoLog = _gl.GetShaderInfoLog(handle);
            if (!string.IsNullOrWhiteSpace(infoLog))
            {
                throw new Exception($"Error compiling shader of type {type}, failed with error {infoLog}");
            }

            return handle;
        }
    }
}
