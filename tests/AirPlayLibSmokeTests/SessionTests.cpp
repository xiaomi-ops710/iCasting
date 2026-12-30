#include <winsock2.h>
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include <deque>
#include <string>
#include <vector>

#include "FgAirplayChannel.h"
#include "SessionTests.h"
#include "fake_sender.h"
#include "airplay.h"
#include "raop.h"
#include "plist/plist/plist.h"
#include "../../AirPlayCore/YuvConvert.h"

namespace {

#define CHECK(condition) \
	do { \
		if (!(condition)) { \
			fprintf(stderr, "%s(%d): check failed: %s\n", __FILE__, __LINE__, #condition); \
			fflush(stderr); \
			exit(1); \
		} \
	} while (0)

const DWORD kTimeoutMs = 5000;

struct Picture {
	int width;
	int height;
	std::vector<unsigned char> y, u, v;
};

Picture makePicture(int width, int height, int index)
{
	Picture picture;
	picture.width = width;
	picture.height = height;
	picture.y.resize((size_t)width * height);
	picture.u.resize((size_t)(width / 2) * (height / 2));
	picture.v.resize(picture.u.size());
	for (int row = 0; row < height; row++) {
		for (int x = 0; x < width; x++) {
			picture.y[(size_t)row * width + x] = (unsigned char)(1 + (x * 3 + row * 5 + index * 11) % 255);
		}
	}
	for (int row = 0; row < height / 2; row++) {
		for (int x = 0; x < width / 2; x++) {
			picture.u[(size_t)row * (width / 2) + x] = (unsigned char)(1 + (x * 7 + row * 2 + index * 5) % 255);
			picture.v[(size_t)row * (width / 2) + x] = (unsigned char)(1 + (x + row * 9 + index * 3) % 255);
		}
	}
	return picture;
}

std::vector<short> makeAudio(int sampleCount, int index)
{
	std::vector<short> samples((size_t)sampleCount * 2);
	for (size_t i = 0; i < samples.size(); i++) {
		samples[i] = (short)((int)(i * 37 + (size_t)index * 1009) * 13 - 20000);
	}
	return samples;
}

// Everything the receiver reports for one test, guarded by one lock.
class Recorder : public IAirServerCallback {
public:
	Recorder()
		: m_channel(NULL), m_framesOk(0), m_framesBad(0), m_audioOk(0), m_audioBad(0),
		  m_pinRequests(0), m_pinAnswer(1)
	{
		InitializeCriticalSection(&m_lock);
		m_changed = CreateEvent(NULL, FALSE, FALSE, NULL);
	}

	~Recorder()
	{
		if (m_channel != NULL) {
			m_channel->release();
		}
		CloseHandle(m_changed);
		DeleteCriticalSection(&m_lock);
	}

	void expectPicture(const Picture& picture)
	{
		EnterCriticalSection(&m_lock);
		m_expectedPictures.push_back(picture);
		LeaveCriticalSection(&m_lock);
	}

	void expectAudio(const std::vector<short>& samples)
	{
		EnterCriticalSection(&m_lock);
		m_expectedAudio.push_back(samples);
		LeaveCriticalSection(&m_lock);
	}

	void note(const char* event)
	{
		EnterCriticalSection(&m_lock);
		m_events.push_back(event);
		LeaveCriticalSection(&m_lock);
		SetEvent(m_changed);
	}

	std::string events()
	{
		std::string joined;
		EnterCriticalSection(&m_lock);
		for (size_t i = 0; i < m_events.size(); i++) {
			joined += (i ? " " : "") + m_events[i];
		}
		LeaveCriticalSection(&m_lock);
		return joined;
	}

	int count(const char* event)
	{
		int total = 0;
		EnterCriticalSection(&m_lock);
		for (size_t i = 0; i < m_events.size(); i++) {
			total += m_events[i] == event ? 1 : 0;
		}
		LeaveCriticalSection(&m_lock);
		return total;
	}

	// Waits until getter() reaches value. Returns false on timeout.
	template <typename Getter>
	bool waitFor(Getter getter, int value, DWORD timeoutMs = kTimeoutMs)
	{
		const ULONGLONG deadline = GetTickCount64() + timeoutMs;
		for (;;) {
			EnterCriticalSection(&m_lock);
			const int current = getter(*this);
			LeaveCriticalSection(&m_lock);
			if (current >= value) {
				return true;
			}
			const ULONGLONG now = GetTickCount64();
			if (now >= deadline) {
				return false;
			}
			WaitForSingleObject(m_changed, (DWORD)(deadline - now < 50 ? deadline - now : 50));
		}
	}

	bool waitForEvent(const char* event, int value, DWORD timeoutMs = kTimeoutMs)
	{
		const ULONGLONG deadline = GetTickCount64() + timeoutMs;
		while (count(event) < value) {
			if (GetTickCount64() >= deadline) {
				return false;
			}
			WaitForSingleObject(m_changed, 50);
		}
		return true;
	}

	static int framesOk(Recorder& recorder) { return recorder.m_framesOk; }
	static int framesBad(Recorder& recorder) { return recorder.m_framesBad; }
	static int audioOk(Recorder& recorder) { return recorder.m_audioOk; }
	static int audioBad(Recorder& recorder) { return recorder.m_audioBad; }
	static int pinRequests(Recorder& recorder) { return recorder.m_pinRequests; }

	int value(int (*getter)(Recorder&))
	{
		EnterCriticalSection(&m_lock);
		const int current = getter(*this);
		LeaveCriticalSection(&m_lock);
		return current;
	}

	void setPinAnswer(int allow)
	{
		EnterCriticalSection(&m_lock);
		m_pinAnswer = allow;
		LeaveCriticalSection(&m_lock);
	}

	std::string lastPin()
	{
		EnterCriticalSection(&m_lock);
		std::string pin = m_lastPin;
		LeaveCriticalSection(&m_lock);
		return pin;
	}

	// Receiver callbacks (network threads).
	void onVideo(h264_decode_struct* data, const char* name, const char* id)
	{
		// Same hand-over as FgAirplayServer::video_process.
		if (m_channel == NULL) {
			m_channel = new FgAirplayChannel(this);
		}
		SFgH264Data packet = {};
		std::vector<unsigned char> copy(data->data, data->data + data->data_len);
		packet.size = data->data_len;
		packet.data = copy.data();
		packet.is_key = data->frame_type == 0 ? 1 : 0;
		m_channel->decodeH264Data(&packet, name, id);
	}

	void onAudio(pcm_data_struct* data)
	{
		EnterCriticalSection(&m_lock);
		bool ok = false;
		if (!m_expectedAudio.empty()) {
			const std::vector<short>& expected = m_expectedAudio.front();
			ok = data->sample_rate == 44100 && data->channels == 2 && data->bits_per_sample == 16 &&
				data->data_len == (int)(expected.size() * sizeof(short)) &&
				memcmp(data->data, expected.data(), (size_t)data->data_len) == 0;
			m_expectedAudio.pop_front();
		}
		ok ? m_audioOk++ : m_audioBad++;
		LeaveCriticalSection(&m_lock);
		SetEvent(m_changed);
	}

	int onPinRequest(const char* pin)
	{
		EnterCriticalSection(&m_lock);
		m_pinRequests++;
		m_lastPin = pin;
		const int answer = m_pinAnswer;
		LeaveCriticalSection(&m_lock);
		SetEvent(m_changed);
		return answer;
	}

	// IAirServerCallback: only outputVideo is used, by the decoder channel.
	void connected(const char*, const char*) override {}
	void disconnected(const char*, const char*) override {}
	void outputAudio(SFgAudioFrame*, const char*, const char*) override {}
	void outputH264AccessUnit(SFgH264AccessUnit*, const char*, const char*) override {}
	void videoGeometryChanged(float, float, float, float, const char*, const char*) override {}
	void videoSenderPausedChanged(bool, const char*, const char*) override {}
	void setVolume(float, const char*, const char*) override {}
	bool approvePairingRequest(const char*, const char*, const char*, const char*, const char*,
		const char*, const char*, const char*) override { return true; }
	bool requestPinApproval(const char*, const char*) override { return false; }
	void log(int, const char*) override {}

	void outputVideo(SFgVideoFrame* frame, const char*, const char*) override
	{
		EnterCriticalSection(&m_lock);
		bool ok = false;
		if (!m_expectedPictures.empty()) {
			const Picture& expected = m_expectedPictures.front();
			ok = matches(frame, expected);
			m_expectedPictures.pop_front();
		}
		ok ? m_framesOk++ : m_framesBad++;
		LeaveCriticalSection(&m_lock);
		SetEvent(m_changed);
	}

private:
	static bool planeMatches(const unsigned char* data, unsigned int pitch, unsigned int length,
		const std::vector<unsigned char>& expected, int width, int height)
	{
		if (pitch < (unsigned int)width || length < pitch * (unsigned int)(height - 1) + (unsigned int)width) {
			return false;
		}
		for (int row = 0; row < height; row++) {
			if (memcmp(data + (size_t)row * pitch, expected.data() + (size_t)row * width, (size_t)width) != 0) {
				return false;
			}
		}
		return true;
	}

	static bool matches(const SFgVideoFrame* frame, const Picture& expected)
	{
		if ((int)frame->width != expected.width || (int)frame->height != expected.height ||
			frame->data == NULL ||
			frame->dataTotalLen != frame->dataLen[0] + frame->dataLen[1] + frame->dataLen[2]) {
			return false;
		}
		const unsigned char* y = frame->data;
		const unsigned char* u = y + frame->dataLen[0];
		const unsigned char* v = u + frame->dataLen[1];
		return planeMatches(y, frame->pitch[0], frame->dataLen[0], expected.y, expected.width, expected.height) &&
			planeMatches(u, frame->pitch[1], frame->dataLen[1], expected.u, expected.width / 2, expected.height / 2) &&
			planeMatches(v, frame->pitch[2], frame->dataLen[2], expected.v, expected.width / 2, expected.height / 2);
	}

	CRITICAL_SECTION m_lock;
	HANDLE m_changed;
	FgAirplayChannel* m_channel;
	std::deque<Picture> m_expectedPictures;
	std::deque<std::vector<short> > m_expectedAudio;
	std::vector<std::string> m_events;
	int m_framesOk;
	int m_framesBad;
	int m_audioOk;
	int m_audioBad;
	int m_pinRequests;
	int m_pinAnswer;
	std::string m_lastPin;
};

void onConnected(void* cls, const char*, const char*) { ((Recorder*)cls)->note("connected"); }
void onDisconnected(void* cls, const char*, const char*) { ((Recorder*)cls)->note("disconnected"); }
void onAudio(void* cls, pcm_data_struct* data, const char*, const char*) { ((Recorder*)cls)->onAudio(data); }
void onVideo(void* cls, h264_decode_struct* data, const char* name, const char* id) { ((Recorder*)cls)->onVideo(data, name, id); }
void onPaused(void* cls, int paused, const char*, const char*) { ((Recorder*)cls)->note(paused ? "paused" : "resumed"); }
int onPinRequest(void* cls, const char*, const char* pin) { return ((Recorder*)cls)->onPinRequest(pin); }

void writeLog(void*, int, const char* message)
{
	fprintf(stderr, "  %s\n", message);
}

struct Receiver {
	Recorder recorder;
	raop_t* raop;
	unsigned short port;

	explicit Receiver(const char* pin = NULL)
		: raop(NULL), port(0)
	{
		raop_callbacks_t callbacks = {};
		callbacks.cls = &recorder;
		callbacks.connected = onConnected;
		callbacks.disconnected = onDisconnected;
		callbacks.audio_process = onAudio;
		callbacks.video_process = onVideo;
		callbacks.video_set_sender_paused = onPaused;
		callbacks.pin_request = onPinRequest;
		raop = raop_init(10, &callbacks);
		CHECK(raop != NULL);
		if (getenv("AIRPLAY_SMOKE_VERBOSE") != NULL) {
			raop_set_log_level(raop, RAOP_LOG_DEBUG);
			raop_set_log_callback(raop, writeLog, NULL);
		}
		raop_set_password(raop, pin);
		CHECK(raop_start(raop, &port) == 1);
		raop_set_port(raop, port);
	}

	~Receiver()
	{
		raop_destroy(raop);
	}
};

void sendPictures(Receiver& receiver, fake_sender_t* sender, int width, int height, int firstIndex, int count)
{
	for (int i = 0; i < count; i++) {
		const Picture picture = makePicture(width, height, firstIndex + i);
		receiver.recorder.expectPicture(picture);
		CHECK(fake_sender_send_picture(sender, width, height, picture.y.data(), picture.u.data(), picture.v.data()) == 0);
	}
}

void checkMirrorSession()
{
	Receiver receiver;
	Recorder& recorder = receiver.recorder;
	fake_sender_t* sender = fake_sender_create(receiver.port, "Smoke iPhone", "AA:BB:CC:DD:EE:01");
	CHECK(sender != NULL);
	CHECK(fake_sender_pair(sender) == 0);
	CHECK(fake_sender_setup_session(sender) == 200);
	CHECK(recorder.count("connected") == 0);
	CHECK(fake_sender_setup_mirror(sender) == 200);
	CHECK(recorder.waitForEvent("connected", 1));

	CHECK(fake_sender_send_codec(sender, 64, 48) == 0);
	sendPictures(receiver, sender, 64, 48, 0, 3);
	CHECK(recorder.waitFor(Recorder::framesOk, 3));

	// A size that is not a whole number of macroblocks is cropped by the
	// decoder, so its lines are wider than the picture.
	CHECK(fake_sender_send_codec(sender, 50, 38) == 0);
	sendPictures(receiver, sender, 50, 38, 10, 2);
	CHECK(recorder.waitFor(Recorder::framesOk, 5));

	CHECK(fake_sender_setup_audio(sender, 2, 352) == 200);
	for (int i = 0; i < 4; i++) {
		const std::vector<short> samples = makeAudio(352, i);
		recorder.expectAudio(samples);
		CHECK(fake_sender_send_alac(sender, samples.data(), 352, -1) == 0);
	}
	CHECK(recorder.waitFor(Recorder::audioOk, 4));

	// The sender pauses, replaces its data connection and resumes.
	CHECK(fake_sender_send_pause(sender, 1) == 0);
	CHECK(recorder.waitForEvent("paused", 1));
	CHECK(fake_sender_reconnect_mirror(sender) == 0);
	CHECK(fake_sender_send_pause(sender, 0) == 0);
	CHECK(recorder.waitForEvent("resumed", 1));

	CHECK(fake_sender_teardown(sender, 110) == 200);
	CHECK(fake_sender_teardown(sender, 96) == 200);
	CHECK(fake_sender_teardown(sender, 0) == 200);
	fake_sender_destroy(sender);
	CHECK(recorder.waitForEvent("disconnected", 1));

	CHECK(recorder.value(Recorder::framesBad) == 0);
	CHECK(recorder.value(Recorder::audioBad) == 0);
	CHECK(recorder.count("connected") == 1);
	CHECK(recorder.count("disconnected") == 1);
	puts("Validated a mirroring session: pairing, H.264 at two sizes, ALAC audio, pause and teardown.");
}

void checkAudioOnlySession()
{
	Receiver receiver;
	Recorder& recorder = receiver.recorder;
	fake_sender_t* sender = fake_sender_create(receiver.port, "Smoke iPad", "AA:BB:CC:DD:EE:02");
	CHECK(sender != NULL);
	CHECK(fake_sender_pair(sender) == 0);
	CHECK(fake_sender_setup_session(sender) == 200);
	CHECK(fake_sender_setup_audio(sender, 1, 352) == 200);
	CHECK(recorder.waitForEvent("connected", 1));
	for (int i = 0; i < 4; i++) {
		const std::vector<short> samples = makeAudio(352, 100 + i);
		recorder.expectAudio(samples);
		CHECK(fake_sender_send_pcm(sender, samples.data(), 352) == 0);
	}
	CHECK(recorder.waitFor(Recorder::audioOk, 4));
	CHECK(fake_sender_teardown(sender, 96) == 200);
	CHECK(recorder.waitForEvent("disconnected", 1));
	fake_sender_destroy(sender);
	CHECK(recorder.value(Recorder::audioBad) == 0);
	CHECK(recorder.events() == "connected disconnected");
	puts("Validated an audio-only session with PCM audio.");
}

// What the receiver was asked to do with a video. The HTTP thread writes it
// before it answers, so the test may read it once the answer is there.
struct VideoRecorder {
	std::string url;
	double start = -1.0, rate = -1.0, position = -1.0, volume = -1.0;
	int plays = 0, stops = 0;
	airplay_video_info_t info = {};
};

int onVideoPlay(void* cls, const char* url, double start, const unsigned char*, int remotelen)
{
	VideoRecorder* video = (VideoRecorder*)cls;
	CHECK(remotelen == 4);
	video->plays++;
	video->url = url;
	video->start = start;
	video->info.state = AIRPLAY_VIDEO_LOADING;
	return 1;
}
void onVideoStop(void* cls)
{
	((VideoRecorder*)cls)->stops++;
	((VideoRecorder*)cls)->info.state = AIRPLAY_VIDEO_IDLE;
}
void onVideoRate(void* cls, double rate) { ((VideoRecorder*)cls)->rate = rate; }
void onVideoSeek(void* cls, double position) { ((VideoRecorder*)cls)->position = position; }
void onVideoVolume(void* cls, double volume) { ((VideoRecorder*)cls)->volume = volume; }
void onVideoInfo(void* cls, airplay_video_info_t* info) { *info = ((VideoRecorder*)cls)->info; }

// One keep-alive connection from 127.0.0.<host>.
class HttpClient {
public:
	HttpClient(unsigned short port, unsigned char host)
		: m_socket(socket(AF_INET, SOCK_STREAM, IPPROTO_TCP))
	{
		CHECK(m_socket != INVALID_SOCKET);
		const DWORD timeout = kTimeoutMs;
		setsockopt(m_socket, SOL_SOCKET, SO_RCVTIMEO, (const char*)&timeout, sizeof(timeout));
		sockaddr_in address = {};
		address.sin_family = AF_INET;
		address.sin_addr.s_addr = htonl(0x7F000000 | host);
		CHECK(bind(m_socket, (const sockaddr*)&address, sizeof(address)) == 0);
		address.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
		address.sin_port = htons(port);
		CHECK(connect(m_socket, (const sockaddr*)&address, sizeof(address)) == 0);
	}

	~HttpClient() { closesocket(m_socket); }

	// Returns the status code; the body is left in body.
	int request(const std::string& line, const std::string& data = "")
	{
		const std::string message = line + " HTTP/1.1\r\nX-Apple-Session-ID: smoke\r\nContent-Length: " +
			std::to_string(data.size()) + "\r\n\r\n" + data;
		CHECK(send(m_socket, message.data(), (int)message.size(), 0) == (int)message.size());
		std::string reply;
		size_t end;
		while ((end = reply.find("\r\n\r\n")) == std::string::npos) {
			receive(reply);
		}
		end += 4;
		// Every reply but the protocol switch says how long it is; otherwise the
		// sender would wait for more.
		const size_t length = reply.find("Content-Length: ");
		const bool switching = reply.find(" 101 ") != std::string::npos;
		CHECK(switching || length < end);
		const size_t bodyLength = switching ? 0 : (size_t)atoi(reply.c_str() + length + 16);
		while (reply.size() < end + bodyLength) {
			receive(reply);
		}
		body = reply.substr(end);
		CHECK(body.size() == bodyLength);
		return atoi(reply.c_str() + 9);
	}

	bool closed()
	{
		char byte;
		return recv(m_socket, &byte, 1, 0) == 0;
	}

	std::string body;

private:
	void receive(std::string& reply)
	{
		char buffer[4096];
		const int count = recv(m_socket, buffer, sizeof(buffer), 0);
		CHECK(count > 0);
		reply.append(buffer, (size_t)count);
	}

	SOCKET m_socket;
};

std::string playRequest(const char* url, double start)
{
	plist_t root = plist_new_dict();
	plist_dict_set_item(root, "Content-Location", plist_new_string(url));
	plist_dict_set_item(root, "Start-Position-Seconds", plist_new_real(start));
	char* data = NULL;
	uint32_t length = 0;
	plist_to_bin(root, &data, &length);
	plist_free(root);
	CHECK(data != NULL);
	const std::string request(data, length);
	free(data);
	return request;
}

void checkVideoStreaming()
{
	const char address[6] = { 2, 0, 0, 0, 0, 1 };
	const std::string play = playRequest("https://example.com/video/master.m3u8", 12.5);
	unsigned short port = 0;

	// Off unless the callbacks are set.
	airplay_t* airplay = airplay_init(10);
	CHECK(airplay != NULL);
	CHECK(airplay_start(airplay, &port, address, sizeof(address)) == 1);
	{
		HttpClient sender(port, 1);
		CHECK(sender.request("GET /server-info") == 200);
		CHECK(sender.body.find("<integer>1518337766</integer>") != std::string::npos);
	}
	airplay_destroy(airplay);

	VideoRecorder video;
	airplay_video_callbacks_t callbacks = {};
	callbacks.cls = &video;
	callbacks.play = onVideoPlay;
	callbacks.stop = onVideoStop;
	callbacks.set_rate = onVideoRate;
	callbacks.seek = onVideoSeek;
	callbacks.set_volume = onVideoVolume;
	callbacks.get_info = onVideoInfo;
	port = 0;
	airplay = airplay_init(10);
	CHECK(airplay != NULL);
	airplay_set_video_callbacks(airplay, &callbacks);
	CHECK(airplay_start(airplay, &port, address, sizeof(address)) == 1);
	{
		HttpClient events(port, 1);
		CHECK(events.request("POST /reverse") == 101);

		HttpClient sender(port, 1);
		CHECK(sender.request("GET /server-info") == 200);
		CHECK(sender.body.find("<integer>1518337783</integer>") != std::string::npos);
		CHECK(sender.request("GET /playback-info") == 200);
		CHECK(sender.body.find("<key>readyToPlay</key><false/>") != std::string::npos);

		// Only web addresses are opened, and garbage is refused.
		CHECK(sender.request("POST /play", playRequest("file:///C:/Windows/win.ini", 0)) == 400);
		CHECK(sender.request("POST /play", playRequest("mlhls://localhost/master.m3u8", 0)) == 400);
		CHECK(sender.request("POST /play", "not a property list") == 400);
		CHECK(sender.request("POST /play") == 400);
		CHECK(video.plays == 0);

		CHECK(sender.request("POST /play", play) == 200);
		CHECK(video.url == "https://example.com/video/master.m3u8" && video.start == 12.5);
		video.info.state = AIRPLAY_VIDEO_READY;
		video.info.duration = 100.0;
		video.info.position = 12.5;
		video.info.rate = 1.0;
		CHECK(sender.request("GET /playback-info") == 200);
		CHECK(sender.body.find("<key>readyToPlay</key><true/>") != std::string::npos);
		CHECK(sender.body.find("<key>position</key><real>12.500000</real>") != std::string::npos);
		CHECK(sender.request("GET /scrub") == 200);
		CHECK(sender.body == "duration: 100.000000\r\nposition: 12.500000\r\n");

		CHECK(sender.request("POST /rate?value=0.000000") == 200 && video.rate == 0.0);
		CHECK(sender.request("POST /scrub?position=42.25") == 200 && video.position == 42.25);
		CHECK(sender.request("POST /volume?volume=0.5") == 200 && video.volume == 0.5);
		CHECK(sender.request("POST /rate?value=nan") == 400 && video.rate == 0.0);
		CHECK(sender.request("POST /scrub?position=-1") == 400 && video.position == 42.25);
		CHECK(sender.request("PUT /setProperty?actionAtItemEnd") == 200);

		// Another device neither takes the video over nor controls it.
		HttpClient other(port, 2);
		CHECK(other.request("POST /play", play) == 453);
		CHECK(other.request("POST /stop") == 200);
		CHECK(other.request("GET /playback-info") == 200);
		CHECK(other.body.find("<key>readyToPlay</key><false/>") != std::string::npos);
		CHECK(video.plays == 1 && video.stops == 0);

		CHECK(sender.request("POST /stop") == 200 && video.stops == 1);
		CHECK(other.request("POST /play", play) == 200 && video.plays == 2);

		video.info.state = AIRPLAY_VIDEO_FINISHED;
		CHECK(other.request("GET /playback-info") == 200 && other.body.empty());
		CHECK(other.closed());
	}
	airplay_destroy(airplay);
	puts("Validated video streaming requests: play, pause, seek, volume, busy and end.");
}

} // namespace

void checkYuvConvertAndRotation()
{
	// 4x2 image: left 2x2 is pure red-ish, right 2x2 is pure white/black blocks.
	// Using JPEG full-range matrix:
	//   White: Y=255, U=128, V=128 -> (255,255,255)
	//   Black: Y=0,   U=128, V=128 -> (0,0,0)
	//   Red:   Y=76,  U=85,  V=255 -> R~255, G~0, B~0
	//   Blue:  Y=29,  U=255, V=107 -> R~0, G~0, B~255
	const uint8_t y[8] = {
		76, 76, 255, 255,
		29, 29,   0,   0,
	};
	const uint8_t u[2] = { 85, 128 };
	const uint8_t v[2] = { 255, 128 };
	// Top row left=(76,85,255) red, top row right=(255,128,128) white;
	// Bottom row left=(29,85,255) -> actually keep 2x2 uniform quadrants on 4x2:
	uint8_t y2[8] = {
		255, 255, 0, 0,
		255, 255, 0, 0,
	};
	uint8_t u2[2] = { 128, 128 };
	uint8_t v2[2] = { 128, 128 };
	(void)y; (void)u; (void)v;

	// Color accuracy check: Red (76,85,255), Green (150,44,21), Blue (29,255,107), White (255,128,128), Black (0,128,128).
	auto checkColor = [](uint8_t cy, uint8_t cu, uint8_t cv, int er, int eg, int eb) {
		uint8_t yp[4] = { cy, cy, cy, cy };
		uint8_t up[1] = { cu };
		uint8_t vp[1] = { cv };
		uint8_t bgra[16] = {};
		int ow = 0, oh = 0;
		ConvertYuv420pToBgraRotated(yp, 2, up, 1, vp, 1, 2, 2, 0, bgra, &ow, &oh);
		CHECK(ow == 2 && oh == 2 && bgra[3] == 255);
		CHECK(abs((int)bgra[2] - er) <= 3 && abs((int)bgra[1] - eg) <= 3 && abs((int)bgra[0] - eb) <= 3);
	};
	checkColor(255, 128, 128, 255, 255, 255);
	checkColor(0, 128, 128, 0, 0, 0);
	checkColor(76, 85, 255, 255, 0, 0);
	checkColor(150, 44, 21, 0, 255, 0);
	checkColor(29, 255, 107, 0, 0, 255);

	// Rotation check on 4x2 (left=white, right=black):
	uint8_t bgra[32] = {};
	int ow = 0, oh = 0;
	ConvertYuv420pToBgraRotated(y2, 4, u2, 2, v2, 2, 4, 2, 0, bgra, &ow, &oh);
	CHECK(ow == 4 && oh == 2 && bgra[0] == 255 && bgra[3 * 4] == 0);

	ConvertYuv420pToBgraRotated(y2, 4, u2, 2, v2, 2, 4, 2, 90, bgra, &ow, &oh);
	CHECK(ow == 2 && oh == 4 && bgra[0] == 255 && bgra[(3 * 2) * 4] == 0);

	ConvertYuv420pToBgraRotated(y2, 4, u2, 2, v2, 2, 4, 2, 180, bgra, &ow, &oh);
	CHECK(ow == 4 && oh == 2 && bgra[0] == 0 && bgra[3 * 4] == 255);

	ConvertYuv420pToBgraRotated(y2, 4, u2, 2, v2, 2, 4, 2, 270, bgra, &ow, &oh);
	CHECK(ow == 2 && oh == 4 && bgra[0] == 0 && bgra[(3 * 2) * 4] == 255);

	// YUV color LUT identity, NaN sanitization, and boundary clamping checks.
	YuvColorLut idLut = BuildYuvColorLut(0.0f, 1.0f, 1.0f);
	CHECK(idLut.isIdentity);
	for (int i = 0; i < 256; ++i) {
		CHECK(idLut.yLut[i] == (uint8_t)i && idLut.uvLut[i] == (uint8_t)i);
	}
	YuvColorLut nanLut = BuildYuvColorLut(NAN, INFINITY, -NAN);
	CHECK(nanLut.isIdentity);

	YuvColorLut maxBright = BuildYuvColorLut(1.0f, 1.0f, 1.0f);
	CHECK(!maxBright.isIdentity && maxBright.yLut[200] == 255 && maxBright.yLut[128] == 255);
	YuvColorLut minBright = BuildYuvColorLut(-1.0f, 1.0f, 1.0f);
	CHECK(!minBright.isIdentity && minBright.yLut[0] == 0 && minBright.yLut[128] == 0);
	YuvColorLut highContrast = BuildYuvColorLut(0.0f, 2.0f, 1.0f);
	CHECK(!highContrast.isIdentity && highContrast.yLut[200] == 255 && highContrast.yLut[50] == 0);
	YuvColorLut grayLut = BuildYuvColorLut(0.0f, 1.0f, 0.0f);
	CHECK(!grayLut.isIdentity && grayLut.uvLut[0] == 128 && grayLut.uvLut[255] == 128);
	// Pure red converted with saturation=0 must yield exact grayscale (R == G == B).
	{
		uint8_t ry[4] = { 76, 76, 76, 76 };
		uint8_t ru[1] = { 85 };
		uint8_t rv[1] = { 255 };
		uint8_t gOut[16] = {};
		ConvertYuv420pToBgraAdjusted(ry, 2, ru, 1, rv, 1, 2, 2, 0, false, false, &grayLut, gOut, &ow, &oh);
		CHECK(gOut[0] == gOut[1] && gOut[1] == gOut[2]);
	}

	// All 16 combinations of rotation x screen-space FlipH x FlipV on 4x2 unique-intensity image.
	uint8_t uniqY[8] = { 10, 40, 80, 120, 150, 180, 210, 240 };
	uint8_t uniqU[2] = { 128, 128 };
	uint8_t uniqV[2] = { 128, 128 };
	const int rotations[4] = { 0, 90, 180, 270 };
	for (int ri = 0; ri < 4; ++ri) {
		int rot = rotations[ri];
		for (int fh = 0; fh < 2; ++fh) {
			for (int fv = 0; fv < 2; ++fv) {
				bool screenH = fh != 0;
				bool screenV = fv != 0;
				uint8_t actual[32] = {};
				int aw = 0, ah = 0;
				ConvertYuv420pToBgraAdjusted(uniqY, 4, uniqU, 2, uniqV, 2, 4, 2,
					rot, screenH, screenV, nullptr, actual, &aw, &ah);

				bool sdlFlipH = false, sdlFlipV = false;
				ComputeSdlFlipForScreenFlip(rot, screenH, screenV, &sdlFlipH, &sdlFlipV);

				// Simulate SDL_RenderCopyEx order: PreFlip first, then rotate clockwise.
				uint8_t preFlipY[8] = {};
				for (int sy = 0; sy < 2; ++sy) {
					for (int sx = 0; sx < 4; ++sx) {
						int px = sdlFlipH ? (3 - sx) : sx;
						int py = sdlFlipV ? (1 - sy) : sy;
						preFlipY[py * 4 + px] = uniqY[sy * 4 + sx];
					}
				}
				uint8_t expected[32] = {};
				int ew = 0, eh = 0;
				ConvertYuv420pToBgraRotated(preFlipY, 4, uniqU, 2, uniqV, 2, 4, 2, rot, expected, &ew, &eh);
				CHECK(aw == ew && ah == eh);
				CHECK(memcmp(actual, expected, (size_t)aw * ah * 4) == 0);
			}
		}
	}

	puts("Validated YUV420P->BGRA JPEG color matrix, LUT boundaries, and 16x rotation+flip combinations.");
}

int run_session_tests(void)
{
	checkYuvConvertAndRotation();
	checkVideoStreaming();
	checkMirrorSession();
	checkAudioOnlySession();
	return 0;
}
