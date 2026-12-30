#pragma once
#include <math.h>
#include <stdint.h>

struct YuvColorLut
{
	uint8_t yLut[256];
	uint8_t uvLut[256];
	bool isIdentity;
};

// Builds 256-byte Y and UV lookup tables for brightness/contrast/saturation.
// Neutral values (0, 1, 1) mark isIdentity=true so callers can bypass LUT work.
inline YuvColorLut BuildYuvColorLut(float brightness, float contrast, float saturation)
{
	YuvColorLut lut = {};
	if (!isfinite(brightness)) brightness = 0.0f;
	if (!isfinite(contrast)) contrast = 1.0f;
	if (!isfinite(saturation)) saturation = 1.0f;

	if (brightness < -1.0f) brightness = -1.0f;
	else if (brightness > 1.0f) brightness = 1.0f;
	if (contrast < 0.2f) contrast = 0.2f;
	else if (contrast > 2.0f) contrast = 2.0f;
	if (saturation < 0.0f) saturation = 0.0f;
	else if (saturation > 2.0f) saturation = 2.0f;

	if (fabsf(brightness) < 0.001f &&
		fabsf(contrast - 1.0f) < 0.001f &&
		fabsf(saturation - 1.0f) < 0.001f)
	{
		for (int i = 0; i < 256; ++i) {
			lut.yLut[i] = (uint8_t)i;
			lut.uvLut[i] = (uint8_t)i;
		}
		lut.isIdentity = true;
		return lut;
	}

	const float bOffset = brightness * 128.0f;
	for (int i = 0; i < 256; ++i) {
		long yv = lroundf(((float)i - 128.0f) * contrast + 128.0f + bOffset);
		if (yv < 0) yv = 0;
		else if (yv > 255) yv = 255;
		lut.yLut[i] = (uint8_t)yv;

		long cv = lroundf(((float)i - 128.0f) * saturation + 128.0f);
		if (cv < 0) cv = 0;
		else if (cv > 255) cv = 255;
		lut.uvLut[i] = (uint8_t)cv;
	}
	lut.isIdentity = false;
	return lut;
}

// Applies precomputed Y and UV LUTs to tightly packed YUV 4:2:0 planes.
inline void ApplyYuvColorLutPlanes(
	const uint8_t* srcY, const uint8_t* srcU, const uint8_t* srcV,
	uint8_t* dstY, uint8_t* dstU, uint8_t* dstV,
	int width, int height,
	const YuvColorLut& lut)
{
	if (srcY == nullptr || srcU == nullptr || srcV == nullptr ||
		dstY == nullptr || dstU == nullptr || dstV == nullptr ||
		width <= 0 || height <= 0)
	{
		return;
	}
	const size_t yCount = (size_t)width * (size_t)height;
	for (size_t i = 0; i < yCount; ++i) {
		dstY[i] = lut.yLut[srcY[i]];
	}
	const size_t chromaWidth = (size_t)((width + 1) / 2);
	const size_t chromaHeight = (size_t)((height + 1) / 2);
	const size_t uvCount = chromaWidth * chromaHeight;
	for (size_t i = 0; i < uvCount; ++i) {
		dstU[i] = lut.uvLut[srcU[i]];
		dstV[i] = lut.uvLut[srcV[i]];
	}
}

// SDL_RenderCopyEx applies flip BEFORE clockwise rotation. This converts
// desired post-rotation screen-space flips into the equivalent SDL pre-flips.
inline void ComputeSdlFlipForScreenFlip(
	int rotationDegrees, bool screenFlipH, bool screenFlipV,
	bool* outSdlFlipH, bool* outSdlFlipV)
{
	int rot = ((rotationDegrees % 360) + 360) % 360;
	if (rot == 90 || rot == 270) {
		if (outSdlFlipH != nullptr) *outSdlFlipH = screenFlipV;
		if (outSdlFlipV != nullptr) *outSdlFlipV = screenFlipH;
	} else {
		if (outSdlFlipH != nullptr) *outSdlFlipH = screenFlipH;
		if (outSdlFlipV != nullptr) *outSdlFlipV = screenFlipV;
	}
}

// Converts full-range (JPEG) YUV 4:2:0 planar image into BGRA32 with optional
// color LUT, clockwise rotation, and post-rotation screen-space H/V flip.
inline void ConvertYuv420pToBgraAdjusted(
	const uint8_t* yPlane, int yStride,
	const uint8_t* uPlane, int uStride,
	const uint8_t* vPlane, int vStride,
	int srcWidth, int srcHeight,
	int rotationDegrees,
	bool screenFlipH,
	bool screenFlipV,
	const YuvColorLut* lut,
	uint8_t* outBgra,
	int* outWidth, int* outHeight)
{
	int rot = ((rotationDegrees % 360) + 360) % 360;
	if (rot != 90 && rot != 180 && rot != 270) {
		rot = 0;
	}
	int dstWidth = (rot == 90 || rot == 270) ? srcHeight : srcWidth;
	int dstHeight = (rot == 90 || rot == 270) ? srcWidth : srcHeight;
	if (outWidth != nullptr) *outWidth = dstWidth;
	if (outHeight != nullptr) *outHeight = dstHeight;
	if (outBgra == nullptr || yPlane == nullptr || uPlane == nullptr || vPlane == nullptr ||
		srcWidth <= 0 || srcHeight <= 0) {
		return;
	}

	auto clampByte = [](int value) -> uint8_t {
		return (uint8_t)(value < 0 ? 0 : (value > 255 ? 255 : value));
	};
	const bool applyLut = lut != nullptr && !lut->isIdentity;

	const int dstStride = dstWidth * 4;
	for (int sy = 0; sy < srcHeight; ++sy) {
		const uint8_t* yRow = yPlane + (size_t)sy * yStride;
		const uint8_t* uRow = uPlane + (size_t)(sy / 2) * uStride;
		const uint8_t* vRow = vPlane + (size_t)(sy / 2) * vStride;
		for (int sx = 0; sx < srcWidth; ++sx) {
			uint8_t rawY = yRow[sx];
			uint8_t rawU = uRow[sx / 2];
			uint8_t rawV = vRow[sx / 2];
			if (applyLut) {
				rawY = lut->yLut[rawY];
				rawU = lut->uvLut[rawU];
				rawV = lut->uvLut[rawV];
			}

			const int y = (int)rawY * 65536 + 32768;
			const int u = (int)rawU - 128;
			const int v = (int)rawV - 128;
			const uint8_t r = clampByte((y + 91881 * v) >> 16);
			const uint8_t g = clampByte((y - 22554 * u - 46802 * v) >> 16);
			const uint8_t b = clampByte((y + 116130 * u) >> 16);

			int rx;
			int ry;
			switch (rot) {
			case 90:
				rx = srcHeight - 1 - sy;
				ry = sx;
				break;
			case 180:
				rx = srcWidth - 1 - sx;
				ry = srcHeight - 1 - sy;
				break;
			case 270:
				rx = sy;
				ry = srcWidth - 1 - sx;
				break;
			default:
				rx = sx;
				ry = sy;
				break;
			}
			const int dx = screenFlipH ? (dstWidth - 1 - rx) : rx;
			const int dy = screenFlipV ? (dstHeight - 1 - ry) : ry;
			uint8_t* pixel = outBgra + (size_t)dy * dstStride + (size_t)dx * 4;
			pixel[0] = b;
			pixel[1] = g;
			pixel[2] = r;
			pixel[3] = 255;
		}
	}
}

inline void ConvertYuv420pToBgraRotated(
	const uint8_t* yPlane, int yStride,
	const uint8_t* uPlane, int uStride,
	const uint8_t* vPlane, int vStride,
	int srcWidth, int srcHeight,
	int rotationDegrees,
	uint8_t* outBgra,
	int* outWidth, int* outHeight)
{
	ConvertYuv420pToBgraAdjusted(
		yPlane, yStride, uPlane, uStride, vPlane, vStride,
		srcWidth, srcHeight, rotationDegrees,
		false, false, nullptr,
		outBgra, outWidth, outHeight);
}
