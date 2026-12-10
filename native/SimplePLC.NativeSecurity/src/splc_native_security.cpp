#include "splc_native_security.h"

#include <windows.h>
#include <bcrypt.h>

#include <array>
#include <cstring>
#include <memory>
#include <vector>

namespace {

constexpr uint16_t kSofHandshakeReq  = 0x4853;
constexpr uint16_t kSofHandshakeResp = 0x5353;
constexpr uint16_t kSofSecureData    = 0x5853;
constexpr uint8_t  kProtoV2          = 0x02;

constexpr uint8_t kHkdfInfo[19] = {
    'S','P','L','C','-','S','E','C','-','V','2','-','S','E','S','S','I','O','N'
};

template <size_t N, uint8_t Seed>
struct ObfuscatedKey {
    std::array<uint8_t, N> data{};

    constexpr explicit ObfuscatedKey(const std::array<uint8_t, N>& raw) {
        for (size_t i = 0; i < N; ++i) {
            data[i] = static_cast<uint8_t>(raw[i] ^ static_cast<uint8_t>(Seed + i * 31u));
        }
    }

    void Unscramble(uint8_t* out) const {
        for (size_t i = 0; i < N; ++i) {
            out[i] = static_cast<uint8_t>(data[i] ^ static_cast<uint8_t>(Seed + i * 31u));
        }
    }
};

constexpr ObfuscatedKey<32, 0xA7> kEmbeddedVendorSecret(std::array<uint8_t, 32>{
    0xD6, 0xDF, 0x38, 0x24, 0xAB, 0x4D, 0x65, 0x08,
    0x6D, 0xFA, 0x3D, 0xF5, 0x8B, 0x94, 0xB0, 0x52,
    0x53, 0x58, 0xC2, 0x67, 0xD9, 0x6C, 0xD8, 0xC7,
    0xF3, 0xAB, 0xEE, 0xEE, 0x3A, 0x67, 0x23, 0x45
});

// Factory Root CA Public Key (NIST P-256 X||Y) - scrambled in .rdata
constexpr ObfuscatedKey<64, 0x5D> kEmbeddedRootCaPubXY(std::array<uint8_t, 64>{
    0x3B, 0x18, 0xA7, 0x01, 0x2F, 0xAF, 0x86, 0xDA,
    0xB2, 0xFD, 0x27, 0x9D, 0x38, 0x49, 0xDA, 0x25,
    0x51, 0x91, 0x1E, 0xF4, 0x7D, 0xD6, 0xB5, 0x4A,
    0x19, 0x03, 0x0A, 0x81, 0x22, 0x35, 0xA4, 0x88,
    0x2D, 0x43, 0x58, 0xFE, 0x5B, 0x9C, 0x32, 0x95,
    0x15, 0x75, 0x71, 0x6C, 0xE0, 0x49, 0xFF, 0x3C,
    0x11, 0xC3, 0x7B, 0x75, 0xE4, 0x4D, 0xF8, 0xD3,
    0xCC, 0x17, 0xB1, 0x8B, 0xB0, 0xB1, 0xFA, 0x2B
});

struct SessionContext {
    uint32_t flags = 0;
    BCRYPT_KEY_HANDLE ecdh_key = nullptr;
    uint8_t app_pub_xy[64]{};
    uint8_t app_salt[16]{};
    uint8_t tx_key[32]{};
    uint8_t rx_key[32]{};
    uint32_t session_id = 0;
    uint64_t tx_counter = 0;
    uint64_t expected_rx_counter = 0;
    bool established = false;
};

bool IsDebuggerAttached() {
    if (::IsDebuggerPresent()) {
        return true;
    }
    BOOL remote = FALSE;
    if (::CheckRemoteDebuggerPresent(::GetCurrentProcess(), &remote) && remote) {
        return true;
    }
    return false;
}

inline uint32_t ReadLe32(const uint8_t* p) {
    return static_cast<uint32_t>(p[0]) |
           (static_cast<uint32_t>(p[1]) << 8) |
           (static_cast<uint32_t>(p[2]) << 16) |
           (static_cast<uint32_t>(p[3]) << 24);
}

inline uint64_t ReadLe64(const uint8_t* p) {
    uint64_t v = 0;
    for (int i = 0; i < 8; ++i) {
        v |= static_cast<uint64_t>(p[i]) << (8 * i);
    }
    return v;
}

inline void WriteLe16(uint8_t* p, uint16_t v) {
    p[0] = static_cast<uint8_t>(v & 0xFF);
    p[1] = static_cast<uint8_t>((v >> 8) & 0xFF);
}

inline void WriteLe32(uint8_t* p, uint32_t v) {
    p[0] = static_cast<uint8_t>(v & 0xFF);
    p[1] = static_cast<uint8_t>((v >> 8) & 0xFF);
    p[2] = static_cast<uint8_t>((v >> 16) & 0xFF);
    p[3] = static_cast<uint8_t>((v >> 24) & 0xFF);
}

inline void WriteLe64(uint8_t* p, uint64_t v) {
    for (int i = 0; i < 8; ++i) {
        p[i] = static_cast<uint8_t>((v >> (8 * i)) & 0xFF);
    }
}

inline uint32_t Rotl32(uint32_t v, int n) {
    return (v << n) | (v >> (32 - n));
}

void ChaCha20Block(const uint8_t key32[32], uint32_t counter, const uint8_t nonce12[12], uint8_t out64[64]) {
    uint32_t s[16]{
        0x61707865, 0x3320646e, 0x79622d32, 0x6b206574,
        ReadLe32(key32 + 0),  ReadLe32(key32 + 4),  ReadLe32(key32 + 8),  ReadLe32(key32 + 12),
        ReadLe32(key32 + 16), ReadLe32(key32 + 20), ReadLe32(key32 + 24), ReadLe32(key32 + 28),
        counter, ReadLe32(nonce12 + 0), ReadLe32(nonce12 + 4), ReadLe32(nonce12 + 8)
    };
    uint32_t w[16];
    std::memcpy(w, s, sizeof(s));
    auto qr = [&](int a, int b, int c, int d) {
        w[a] += w[b]; w[d] = Rotl32(w[d] ^ w[a], 16);
        w[c] += w[d]; w[b] = Rotl32(w[b] ^ w[c], 12);
        w[a] += w[b]; w[d] = Rotl32(w[d] ^ w[a], 8);
        w[c] += w[d]; w[b] = Rotl32(w[b] ^ w[c], 7);
    };
    for (int i = 0; i < 10; ++i) {
        qr(0, 4, 8, 12); qr(1, 5, 9, 13); qr(2, 6, 10, 14); qr(3, 7, 11, 15);
        qr(0, 5, 10, 15); qr(1, 6, 11, 12); qr(2, 7, 8, 13); qr(3, 4, 9, 14);
    }
    for (int i = 0; i < 16; ++i) {
        WriteLe32(out64 + i * 4, w[i] + s[i]);
    }
    ::SecureZeroMemory(w, sizeof(w));
}

void ChaCha20Xor(const uint8_t key32[32], uint32_t counter, const uint8_t nonce12[12],
                 const uint8_t* in, uint8_t* out, size_t len) {
    uint8_t ks[64]{};
    size_t off = 0;
    while (off < len) {
        ChaCha20Block(key32, counter++, nonce12, ks);
        size_t chunk = (len - off < 64) ? (len - off) : 64;
        for (size_t i = 0; i < chunk; ++i) {
            out[off + i] = static_cast<uint8_t>(in[off + i] ^ ks[i]);
        }
        off += chunk;
    }
    ::SecureZeroMemory(ks, sizeof(ks));
}

struct Poly1305State {
    uint32_t r[5]{};
    uint32_t h[5]{};
    uint32_t pad[4]{};

    void Init(const uint8_t otk32[32]) {
        r[0] = (ReadLe32(otk32 + 0)) & 0x3ffffffu;
        r[1] = (ReadLe32(otk32 + 3) >> 2) & 0x3ffff03u;
        r[2] = (ReadLe32(otk32 + 6) >> 4) & 0x3ffc0ffu;
        r[3] = (ReadLe32(otk32 + 9) >> 6) & 0x3f03fffu;
        r[4] = (ReadLe32(otk32 + 12) >> 8) & 0x00fffffu;
        std::memset(h, 0, sizeof(h));
        pad[0] = ReadLe32(otk32 + 16);
        pad[1] = ReadLe32(otk32 + 20);
        pad[2] = ReadLe32(otk32 + 24);
        pad[3] = ReadLe32(otk32 + 28);
    }

    void ProcessBlock16(const uint8_t m[16]) {
        const uint32_t s1 = r[1] * 5, s2 = r[2] * 5, s3 = r[3] * 5, s4 = r[4] * 5;
        uint32_t h0 = h[0] + (ReadLe32(m + 0) & 0x3ffffffu);
        uint32_t h1 = h[1] + ((ReadLe32(m + 3) >> 2) & 0x3ffffffu);
        uint32_t h2 = h[2] + ((ReadLe32(m + 6) >> 4) & 0x3ffffffu);
        uint32_t h3 = h[3] + ((ReadLe32(m + 9) >> 6) & 0x3ffffffu);
        uint32_t h4 = h[4] + ((ReadLe32(m + 12) >> 8) | (1u << 24));

        uint64_t d0 = uint64_t(h0) * r[0] + uint64_t(h1) * s4 + uint64_t(h2) * s3 + uint64_t(h3) * s2 + uint64_t(h4) * s1;
        uint64_t d1 = uint64_t(h0) * r[1] + uint64_t(h1) * r[0] + uint64_t(h2) * s4 + uint64_t(h3) * s3 + uint64_t(h4) * s2;
        uint64_t d2 = uint64_t(h0) * r[2] + uint64_t(h1) * r[1] + uint64_t(h2) * r[0] + uint64_t(h3) * s4 + uint64_t(h4) * s3;
        uint64_t d3 = uint64_t(h0) * r[3] + uint64_t(h1) * r[2] + uint64_t(h2) * r[1] + uint64_t(h3) * r[0] + uint64_t(h4) * s4;
        uint64_t d4 = uint64_t(h0) * r[4] + uint64_t(h1) * r[3] + uint64_t(h2) * r[2] + uint64_t(h3) * r[1] + uint64_t(h4) * r[0];

        uint32_t c;
        c = static_cast<uint32_t>(d0 >> 26); h0 = static_cast<uint32_t>(d0) & 0x3ffffffu; d1 += c;
        c = static_cast<uint32_t>(d1 >> 26); h1 = static_cast<uint32_t>(d1) & 0x3ffffffu; d2 += c;
        c = static_cast<uint32_t>(d2 >> 26); h2 = static_cast<uint32_t>(d2) & 0x3ffffffu; d3 += c;
        c = static_cast<uint32_t>(d3 >> 26); h3 = static_cast<uint32_t>(d3) & 0x3ffffffu; d4 += c;
        c = static_cast<uint32_t>(d4 >> 26); h4 = static_cast<uint32_t>(d4) & 0x3ffffffu; h0 += c * 5;
        c = h0 >> 26; h0 &= 0x3ffffffu; h1 += c;

        h[0] = h0; h[1] = h1; h[2] = h2; h[3] = h3; h[4] = h4;
    }

    void UpdatePadded(const uint8_t* data, size_t len) {
        size_t off = 0;
        while (off + 16 <= len) {
            ProcessBlock16(data + off);
            off += 16;
        }
        if (off < len) {
            uint8_t padded[16]{};
            std::memcpy(padded, data + off, len - off);
            ProcessBlock16(padded);
            ::SecureZeroMemory(padded, sizeof(padded));
        }
    }

    void Finish(uint8_t mac16[16]) {
        uint32_t h0 = h[0], h1 = h[1], h2 = h[2], h3 = h[3], h4 = h[4];
        uint32_t c = h1 >> 26; h1 &= 0x3ffffffu; h2 += c;
        c = h2 >> 26; h2 &= 0x3ffffffu; h3 += c;
        c = h3 >> 26; h3 &= 0x3ffffffu; h4 += c;
        c = h4 >> 26; h4 &= 0x3ffffffu; h0 += c * 5;
        c = h0 >> 26; h0 &= 0x3ffffffu; h1 += c;

        uint32_t g0 = h0 + 5; c = g0 >> 26; g0 &= 0x3ffffffu;
        uint32_t g1 = h1 + c; c = g1 >> 26; g1 &= 0x3ffffffu;
        uint32_t g2 = h2 + c; c = g2 >> 26; g2 &= 0x3ffffffu;
        uint32_t g3 = h3 + c; c = g3 >> 26; g3 &= 0x3ffffffu;
        uint32_t g4 = h4 + c - (1u << 26);

        uint32_t mask = (g4 >> 31) - 1u;
        g0 &= mask; g1 &= mask; g2 &= mask; g3 &= mask; g4 &= mask;
        mask = ~mask;
        h0 = (h0 & mask) | g0;
        h1 = (h1 & mask) | g1;
        h2 = (h2 & mask) | g2;
        h3 = (h3 & mask) | g3;
        h4 = (h4 & mask) | g4;

        h0 = ((h0) | (h1 << 26)) & 0xffffffffu;
        h1 = ((h1 >> 6) | (h2 << 20)) & 0xffffffffu;
        h2 = ((h2 >> 12) | (h3 << 14)) & 0xffffffffu;
        h3 = ((h3 >> 18) | (h4 << 8)) & 0xffffffffu;

        uint64_t f = uint64_t(h0) + pad[0]; h0 = static_cast<uint32_t>(f);
        f = uint64_t(h1) + pad[1] + (f >> 32); h1 = static_cast<uint32_t>(f);
        f = uint64_t(h2) + pad[2] + (f >> 32); h2 = static_cast<uint32_t>(f);
        f = uint64_t(h3) + pad[3] + (f >> 32); h3 = static_cast<uint32_t>(f);

        WriteLe32(mac16 + 0, h0);
        WriteLe32(mac16 + 4, h1);
        WriteLe32(mac16 + 8, h2);
        WriteLe32(mac16 + 12, h3);
        ::SecureZeroMemory(this, sizeof(Poly1305State));
    }
};

void ComputePoly1305AeadTag(const uint8_t key32[32], const uint8_t nonce12[12],
                            const uint8_t* aad, size_t aad_len,
                            const uint8_t* ciphertext, size_t ct_len,
                            uint8_t out_tag16[16]) {
    uint8_t otk[64]{};
    ChaCha20Block(key32, 0, nonce12, otk);

    Poly1305State st;
    st.Init(otk);
    st.UpdatePadded(aad, aad_len);
    st.UpdatePadded(ciphertext, ct_len);

    uint8_t lens[16]{};
    WriteLe64(lens + 0, static_cast<uint64_t>(aad_len));
    WriteLe64(lens + 8, static_cast<uint64_t>(ct_len));
    st.ProcessBlock16(lens);
    st.Finish(out_tag16);

    ::SecureZeroMemory(otk, sizeof(otk));
}

bool FixedTimeEquals16(const uint8_t a[16], const uint8_t b[16]) {
    volatile uint8_t diff = 0;
    for (int i = 0; i < 16; ++i) {
        diff = static_cast<uint8_t>(diff | (a[i] ^ b[i]));
    }
    return diff == 0;
}

inline uint32_t Rotr32(uint32_t v, int n) {
    return (v >> n) | (v << (32 - n));
}

struct Sha256State {
    uint32_t state[8]{
        0x6a09e667u, 0xbb67ae85u, 0x3c6ef372u, 0xa54ff53au,
        0x510e527fu, 0x9b05688cu, 0x1f83d9abu, 0x5be0cd19u
    };
    uint64_t bit_len = 0;
    uint8_t buffer[64]{};
    size_t buf_len = 0;

    void Transform(const uint8_t block[64]) {
        static constexpr uint32_t k[64]{
            0x428a2f98u, 0x71374491u, 0xb5c0fbcfu, 0xe9b5dba5u, 0x3956c25bu, 0x59f111f1u, 0x923f82a4u, 0xab1c5ed5u,
            0xd807aa98u, 0x12835b01u, 0x243185beu, 0x550c7dc3u, 0x72be5d74u, 0x80deb1feu, 0x9bdc06a7u, 0xc19bf174u,
            0xe49b69c1u, 0xefbe4786u, 0x0fc19dc6u, 0x240ca1ccu, 0x2de92c6fu, 0x4a7484aau, 0x5cb0a9dcu, 0x76f988dau,
            0x983e5152u, 0xa831c66du, 0xb00327c8u, 0xbf597fc7u, 0xc6e00bf3u, 0xd5a79147u, 0x06ca6351u, 0x14292967u,
            0x27b70a85u, 0x2e1b2138u, 0x4d2c6dfcu, 0x53380d13u, 0x650a7354u, 0x766a0abbu, 0x81c2c92eu, 0x92722c85u,
            0xa2bfe8a1u, 0xa81a664bu, 0xc24b8b70u, 0xc76c51a3u, 0xd192e819u, 0xd6990624u, 0xf40e3585u, 0x106aa070u,
            0x19a4c116u, 0x1e376c08u, 0x2748774cu, 0x34b0bcb5u, 0x391c0cb3u, 0x4ed8aa4au, 0x5b9cca4fu, 0x682e6ff3u,
            0x748f82eeu, 0x78a5636fu, 0x84c87814u, 0x8cc70208u, 0x90befffau, 0xa4506cebu, 0xbef9a3f7u, 0xc67178f2u
        };

        uint32_t w[64]{};
        for (int i = 0; i < 16; ++i) {
            w[i] = (static_cast<uint32_t>(block[i * 4]) << 24) |
                   (static_cast<uint32_t>(block[i * 4 + 1]) << 16) |
                   (static_cast<uint32_t>(block[i * 4 + 2]) << 8) |
                   static_cast<uint32_t>(block[i * 4 + 3]);
        }
        for (int i = 16; i < 64; ++i) {
            uint32_t s0 = Rotr32(w[i - 15], 7) ^ Rotr32(w[i - 15], 18) ^ (w[i - 15] >> 3);
            uint32_t s1 = Rotr32(w[i - 2], 17) ^ Rotr32(w[i - 2], 19) ^ (w[i - 2] >> 10);
            w[i] = w[i - 16] + s0 + w[i - 7] + s1;
        }

        uint32_t a = state[0], b = state[1], c = state[2], d = state[3];
        uint32_t e = state[4], f = state[5], g = state[6], h = state[7];
        for (int i = 0; i < 64; ++i) {
            uint32_t S1 = Rotr32(e, 6) ^ Rotr32(e, 11) ^ Rotr32(e, 25);
            uint32_t ch = (e & f) ^ ((~e) & g);
            uint32_t temp1 = h + S1 + ch + k[i] + w[i];
            uint32_t S0 = Rotr32(a, 2) ^ Rotr32(a, 13) ^ Rotr32(a, 22);
            uint32_t maj = (a & b) ^ (a & c) ^ (b & c);
            uint32_t temp2 = S0 + maj;
            h = g; g = f; f = e; e = d + temp1;
            d = c; c = b; b = a; a = temp1 + temp2;
        }

        state[0] += a; state[1] += b; state[2] += c; state[3] += d;
        state[4] += e; state[5] += f; state[6] += g; state[7] += h;
        ::SecureZeroMemory(w, sizeof(w));
    }

    void Update(const uint8_t* data, size_t len) {
        if (len == 0) return;
        bit_len += static_cast<uint64_t>(len) * 8ULL;
        size_t off = 0;
        if (buf_len > 0) {
            size_t take = (64 - buf_len < len) ? (64 - buf_len) : len;
            std::memcpy(buffer + buf_len, data, take);
            buf_len += take;
            off += take;
            if (buf_len == 64) {
                Transform(buffer);
                buf_len = 0;
            }
        }
        while (off + 64 <= len) {
            Transform(data + off);
            off += 64;
        }
        if (off < len) {
            std::memcpy(buffer, data + off, len - off);
            buf_len = len - off;
        }
    }

    void Finish(uint8_t out32[32]) {
        buffer[buf_len++] = 0x80;
        if (buf_len > 56) {
            while (buf_len < 64) buffer[buf_len++] = 0x00;
            Transform(buffer);
            buf_len = 0;
        }
        while (buf_len < 56) buffer[buf_len++] = 0x00;
        for (int i = 0; i < 8; ++i) {
            buffer[56 + i] = static_cast<uint8_t>((bit_len >> (56 - i * 8)) & 0xFF);
        }
        Transform(buffer);

        for (int i = 0; i < 8; ++i) {
            out32[i * 4 + 0] = static_cast<uint8_t>((state[i] >> 24) & 0xFF);
            out32[i * 4 + 1] = static_cast<uint8_t>((state[i] >> 16) & 0xFF);
            out32[i * 4 + 2] = static_cast<uint8_t>((state[i] >> 8) & 0xFF);
            out32[i * 4 + 3] = static_cast<uint8_t>(state[i] & 0xFF);
        }
        ::SecureZeroMemory(this, sizeof(Sha256State));
    }
};

bool Sha256(const uint8_t* msg, size_t msg_len, uint8_t out32[32]) {
    if (!msg && msg_len > 0) return false;
    Sha256State st;
    st.Update(msg, msg_len);
    st.Finish(out32);
    return true;
}

bool HmacSha256(const uint8_t* key, size_t key_len, const uint8_t* msg, size_t msg_len, uint8_t out32[32]) {
    if ((!key && key_len > 0) || (!msg && msg_len > 0)) return false;

    uint8_t key_block[64]{};
    if (key_len > 64) {
        Sha256(key, key_len, key_block);
    } else if (key_len > 0) {
        std::memcpy(key_block, key, key_len);
    }

    uint8_t k_ipad[64]{};
    uint8_t k_opad[64]{};
    for (int i = 0; i < 64; ++i) {
        k_ipad[i] = static_cast<uint8_t>(key_block[i] ^ 0x36u);
        k_opad[i] = static_cast<uint8_t>(key_block[i] ^ 0x5cu);
    }

    uint8_t inner_hash[32]{};
    Sha256State inner;
    inner.Update(k_ipad, 64);
    inner.Update(msg, msg_len);
    inner.Finish(inner_hash);

    Sha256State outer;
    outer.Update(k_opad, 64);
    outer.Update(inner_hash, 32);
    outer.Finish(out32);

    ::SecureZeroMemory(key_block, sizeof(key_block));
    ::SecureZeroMemory(k_ipad, sizeof(k_ipad));
    ::SecureZeroMemory(k_opad, sizeof(k_opad));
    ::SecureZeroMemory(inner_hash, sizeof(inner_hash));
    return true;
}

bool VerifyEcdsaP256(const uint8_t pub_xy[64], const uint8_t* data, size_t data_len, const uint8_t sig_rs[64]) {
    uint8_t digest[32]{};
    if (!Sha256(data, data_len, digest)) {
        return false;
    }

    BCRYPT_ALG_HANDLE hAlg = nullptr;
    if (!BCRYPT_SUCCESS(::BCryptOpenAlgorithmProvider(&hAlg, BCRYPT_ECDSA_P256_ALGORITHM, nullptr, 0))) {
        return false;
    }

    uint8_t blob[sizeof(BCRYPT_ECCKEY_BLOB) + 64]{};
    auto* hdr = reinterpret_cast<BCRYPT_ECCKEY_BLOB*>(blob);
    hdr->dwMagic = BCRYPT_ECDSA_PUBLIC_P256_MAGIC;
    hdr->cbKey = 32;
    std::memcpy(blob + sizeof(BCRYPT_ECCKEY_BLOB), pub_xy, 64);

    BCRYPT_KEY_HANDLE hKey = nullptr;
    bool verified = false;
    if (BCRYPT_SUCCESS(::BCryptImportKeyPair(hAlg, nullptr, BCRYPT_ECCPUBLIC_BLOB, &hKey, blob, sizeof(blob), 0))) {
        verified = BCRYPT_SUCCESS(::BCryptVerifySignature(
            hKey, nullptr, digest, 32, const_cast<PUCHAR>(sig_rs), 64, 0));
        ::BCryptDestroyKey(hKey);
    }
    ::BCryptCloseAlgorithmProvider(hAlg, 0);
    return verified;
}

bool HkdfSha256Derive(const uint8_t ikm[32], const uint8_t salt[32], const uint8_t* info, size_t info_len, uint8_t okm[68]) {
    uint8_t prk[32]{};
    if (!HmacSha256(salt, 32, ikm, 32, prk)) {
        return false;
    }
    std::vector<uint8_t> t_in(32 + info_len + 1);
    uint8_t t1[32]{};
    std::memcpy(t_in.data(), info, info_len);
    t_in[info_len] = 0x01;
    if (!HmacSha256(prk, 32, t_in.data(), info_len + 1, t1)) {
        ::SecureZeroMemory(prk, sizeof(prk));
        return false;
    }
    std::memcpy(okm, t1, 32);

    uint8_t t2[32]{};
    std::memcpy(t_in.data(), t1, 32);
    std::memcpy(t_in.data() + 32, info, info_len);
    t_in[32 + info_len] = 0x02;
    if (!HmacSha256(prk, 32, t_in.data(), 32 + info_len + 1, t2)) {
        ::SecureZeroMemory(prk, sizeof(prk));
        ::SecureZeroMemory(t1, sizeof(t1));
        return false;
    }
    std::memcpy(okm + 32, t2, 32);

    uint8_t t3[32]{};
    std::memcpy(t_in.data(), t2, 32);
    std::memcpy(t_in.data() + 32, info, info_len);
    t_in[32 + info_len] = 0x03;
    if (!HmacSha256(prk, 32, t_in.data(), 32 + info_len + 1, t3)) {
        ::SecureZeroMemory(prk, sizeof(prk));
        ::SecureZeroMemory(t1, sizeof(t1));
        ::SecureZeroMemory(t2, sizeof(t2));
        return false;
    }
    std::memcpy(okm + 64, t3, 4);
    ::SecureZeroMemory(prk, sizeof(prk));
    ::SecureZeroMemory(t1, sizeof(t1));
    ::SecureZeroMemory(t2, sizeof(t2));
    ::SecureZeroMemory(t3, sizeof(t3));
    return true;
}

} // namespace

extern "C" {

SPLC_API int32_t __cdecl splc_sec_check_integrity(uint32_t flags) {
    if ((flags & 0x1u) == 0 && IsDebuggerAttached()) {
        return SPLC_ERR_TAMPER;
    }
    return SPLC_ERR_OK;
}

SPLC_API int32_t __cdecl splc_sec_create_session(void** out_handle, uint32_t flags) {
    if (!out_handle) return SPLC_ERR_INVALID_ARG;
    if ((flags & 0x1u) == 0 && IsDebuggerAttached()) {
        return SPLC_ERR_TAMPER;
    }
    auto* ctx = new (std::nothrow) SessionContext();
    if (!ctx) return SPLC_ERR_CRYPTO_FAIL;
    ctx->flags = flags;
    *out_handle = ctx;
    return SPLC_ERR_OK;
}

SPLC_API int32_t __cdecl splc_sec_build_handshake_req(
    void* handle,
    const uint8_t* vendor_secret32,
    uint8_t* out_req92,
    int32_t* out_written) {
    if (!handle || !out_req92 || !out_written) return SPLC_ERR_INVALID_ARG;
    auto* ctx = static_cast<SessionContext*>(handle);
    if ((ctx->flags & 0x1u) == 0 && IsDebuggerAttached()) {
        return SPLC_ERR_TAMPER;
    }

    uint8_t local_secret[32]{};
    const uint8_t* secret_ptr = vendor_secret32;
    if (!secret_ptr) {
        kEmbeddedVendorSecret.Unscramble(local_secret);
        secret_ptr = local_secret;
    }

    if (ctx->ecdh_key) {
        ::BCryptDestroyKey(ctx->ecdh_key);
        ctx->ecdh_key = nullptr;
    }

    BCRYPT_ALG_HANDLE hAlg = nullptr;
    if (!BCRYPT_SUCCESS(::BCryptOpenAlgorithmProvider(&hAlg, BCRYPT_ECDH_P256_ALGORITHM, nullptr, 0))) {
        return SPLC_ERR_CRYPTO_FAIL;
    }

    BCRYPT_KEY_HANDLE hKey = nullptr;
    if (!BCRYPT_SUCCESS(::BCryptGenerateKeyPair(hAlg, &hKey, 256, 0)) ||
        !BCRYPT_SUCCESS(::BCryptFinalizeKeyPair(hKey, 0))) {
        if (hKey) ::BCryptDestroyKey(hKey);
        ::BCryptCloseAlgorithmProvider(hAlg, 0);
        return SPLC_ERR_CRYPTO_FAIL;
    }

    uint8_t pub_blob[sizeof(BCRYPT_ECCKEY_BLOB) + 64]{};
    ULONG cb = 0;
    if (!BCRYPT_SUCCESS(::BCryptExportKey(hKey, nullptr, BCRYPT_ECCPUBLIC_BLOB, pub_blob, sizeof(pub_blob), &cb, 0))) {
        ::BCryptDestroyKey(hKey);
        ::BCryptCloseAlgorithmProvider(hAlg, 0);
        return SPLC_ERR_CRYPTO_FAIL;
    }
    ::BCryptCloseAlgorithmProvider(hAlg, 0);

    ctx->ecdh_key = hKey;
    std::memcpy(ctx->app_pub_xy, pub_blob + sizeof(BCRYPT_ECCKEY_BLOB), 64);

    if (!BCRYPT_SUCCESS(::BCryptGenRandom(nullptr, ctx->app_salt, 16, BCRYPT_USE_SYSTEM_PREFERRED_RNG))) {
        return SPLC_ERR_CRYPTO_FAIL;
    }

    uint8_t mac_in[80]{};
    std::memcpy(mac_in, ctx->app_salt, 16);
    std::memcpy(mac_in + 16, ctx->app_pub_xy, 64);
    uint8_t mac[32]{};
    bool mac_ok = HmacSha256(secret_ptr, 32, mac_in, sizeof(mac_in), mac);
    ::SecureZeroMemory(local_secret, sizeof(local_secret));
    if (!mac_ok) {
        return SPLC_ERR_CRYPTO_FAIL;
    }

    WriteLe16(out_req92, kSofHandshakeReq);
    out_req92[2] = kProtoV2;
    out_req92[3] = 0x00;
    std::memcpy(out_req92 + 4, ctx->app_pub_xy, 64);
    std::memcpy(out_req92 + 68, ctx->app_salt, 16);
    std::memcpy(out_req92 + 84, mac, 8);
    *out_written = 92;
    ::SecureZeroMemory(mac, sizeof(mac));
    return SPLC_ERR_OK;
}

SPLC_API int32_t __cdecl splc_sec_verify_handshake_resp(
    void* handle,
    const uint8_t* root_ca_pub64,
    const uint8_t* cert144,
    int32_t cert_len,
    const uint8_t* resp148,
    int32_t resp_len,
    uint8_t* out_status_code) {
    if (!handle || !cert144 || cert_len != 144 || !resp148 || resp_len != 148 || !out_status_code) {
        return SPLC_ERR_INVALID_ARG;
    }
    auto* ctx = static_cast<SessionContext*>(handle);
    if (!ctx->ecdh_key) return SPLC_ERR_INVALID_ARG;

    uint16_t sof = static_cast<uint16_t>(resp148[0]) | (static_cast<uint16_t>(resp148[1]) << 8);
    if (sof != kSofHandshakeResp) return SPLC_ERR_BAD_SIG;
    *out_status_code = resp148[2];

    uint8_t local_root_pub[64]{};
    const uint8_t* root_pub_ptr = root_ca_pub64;
    if (!root_pub_ptr) {
        kEmbeddedRootCaPubXY.Unscramble(local_root_pub);
        root_pub_ptr = local_root_pub;
    }

    bool cert_ok = VerifyEcdsaP256(root_pub_ptr, cert144, 80, cert144 + 80);
    ::SecureZeroMemory(local_root_pub, sizeof(local_root_pub));
    if (!cert_ok) {
        return SPLC_ERR_BAD_CERT;
    }

    uint8_t challenge_in[162]{};
    std::memcpy(challenge_in + 0, ctx->app_salt, 16);
    std::memcpy(challenge_in + 16, resp148 + 68, 16);
    std::memcpy(challenge_in + 32, resp148 + 4, 64);
    std::memcpy(challenge_in + 96, ctx->app_pub_xy, 64);
    challenge_in[160] = resp148[2]; // status_code
    challenge_in[161] = kProtoV2;   // protocol_version (0x02, chống hạ cấp; không phải resp148[3] mcu_hw_revision)
    if (!VerifyEcdsaP256(cert144 + 16, challenge_in, sizeof(challenge_in), resp148 + 84)) {
        return SPLC_ERR_BAD_SIG;
    }

    BCRYPT_ALG_HANDLE hAlg = nullptr;
    if (!BCRYPT_SUCCESS(::BCryptOpenAlgorithmProvider(&hAlg, BCRYPT_ECDH_P256_ALGORITHM, nullptr, 0))) {
        return SPLC_ERR_CRYPTO_FAIL;
    }
    uint8_t peer_blob[sizeof(BCRYPT_ECCKEY_BLOB) + 64]{};
    auto* hdr = reinterpret_cast<BCRYPT_ECCKEY_BLOB*>(peer_blob);
    hdr->dwMagic = BCRYPT_ECDH_PUBLIC_P256_MAGIC;
    hdr->cbKey = 32;
    std::memcpy(peer_blob + sizeof(BCRYPT_ECCKEY_BLOB), resp148 + 4, 64);

    BCRYPT_KEY_HANDLE hPeer = nullptr;
    BCRYPT_SECRET_HANDLE hSecret = nullptr;
    uint8_t shared[32]{};
    bool ok = false;
    if (BCRYPT_SUCCESS(::BCryptImportKeyPair(hAlg, nullptr, BCRYPT_ECCPUBLIC_BLOB, &hPeer, peer_blob, sizeof(peer_blob), 0)) &&
        BCRYPT_SUCCESS(::BCryptSecretAgreement(ctx->ecdh_key, hPeer, &hSecret, 0))) {
        ULONG cbOut = 0;
        if (BCRYPT_SUCCESS(::BCryptDeriveKey(hSecret, BCRYPT_KDF_RAW_SECRET, nullptr, shared, sizeof(shared), &cbOut, 0))) {
            // BCrypt KDF_RAW_SECRET returns little-endian X; reverse to Big-Endian
            for (int i = 0; i < 16; ++i) std::swap(shared[i], shared[31 - i]);
            ok = true;
        }
    }
    if (hSecret) ::BCryptDestroySecret(hSecret);
    if (hPeer) ::BCryptDestroyKey(hPeer);
    ::BCryptCloseAlgorithmProvider(hAlg, 0);

    if (!ok) return SPLC_ERR_CRYPTO_FAIL;

    uint8_t combined_salt[32]{};
    std::memcpy(combined_salt, ctx->app_salt, 16);
    std::memcpy(combined_salt + 16, resp148 + 68, 16);
    uint8_t okm[68]{};
    bool hkdf_ok = HkdfSha256Derive(shared, combined_salt, kHkdfInfo, sizeof(kHkdfInfo), okm);
    ::SecureZeroMemory(shared, sizeof(shared));
    if (!hkdf_ok) return SPLC_ERR_CRYPTO_FAIL;

    std::memcpy(ctx->tx_key, okm, 32);
    std::memcpy(ctx->rx_key, okm + 32, 32);
    ctx->session_id = ReadLe32(okm + 64);
    ctx->tx_counter = 0;
    ctx->expected_rx_counter = 0;
    ctx->established = true;
    ::SecureZeroMemory(okm, sizeof(okm));
    return SPLC_ERR_OK;
}

SPLC_API int32_t __cdecl splc_sec_encrypt_frame(
    void* handle,
    const uint8_t* plaintext,
    int32_t plain_len,
    uint8_t* out_frame,
    int32_t* in_out_len) {
    if (!handle || !plaintext || plain_len <= 0 || plain_len > 216 || !out_frame || !in_out_len) {
        return SPLC_ERR_INVALID_ARG;
    }
    auto* ctx = static_cast<SessionContext*>(handle);
    if (!ctx->established) return SPLC_ERR_INVALID_ARG;
    if (ctx->tx_counter == UINT64_MAX) return SPLC_ERR_REKEY_REQUIRED;

    int32_t needed = 16 + plain_len + 16;
    if (*in_out_len < needed) return SPLC_ERR_INVALID_ARG;

    WriteLe16(out_frame + 0, kSofSecureData);
    WriteLe16(out_frame + 2, static_cast<uint16_t>(plain_len));
    WriteLe32(out_frame + 4, ctx->session_id);
    WriteLe64(out_frame + 8, ctx->tx_counter);

    uint8_t nonce[12]{};
    WriteLe32(nonce + 0, ctx->session_id);
    WriteLe64(nonce + 4, ctx->tx_counter);

    ChaCha20Xor(ctx->tx_key, 1, nonce, plaintext, out_frame + 16, static_cast<size_t>(plain_len));
    ComputePoly1305AeadTag(
        ctx->tx_key,
        nonce,
        out_frame,
        16,
        out_frame + 16,
        static_cast<size_t>(plain_len),
        out_frame + 16 + plain_len);
    ctx->tx_counter++;
    *in_out_len = needed;
    return SPLC_ERR_OK;
}

SPLC_API int32_t __cdecl splc_sec_decrypt_frame(
    void* handle,
    const uint8_t* in_frame,
    int32_t in_len,
    uint8_t* out_plain,
    int32_t* in_out_len) {
    if (!handle || !in_frame || in_len < 33 || !out_plain || !in_out_len) return SPLC_ERR_INVALID_ARG;
    auto* ctx = static_cast<SessionContext*>(handle);
    if (!ctx->established) return SPLC_ERR_INVALID_ARG;

    uint16_t sof = static_cast<uint16_t>(in_frame[0]) | (static_cast<uint16_t>(in_frame[1]) << 8);
    uint16_t plen = static_cast<uint16_t>(in_frame[2]) | (static_cast<uint16_t>(in_frame[3]) << 8);
    uint32_t sid = ReadLe32(in_frame + 4);
    uint64_t ctr = ReadLe64(in_frame + 8);

    if (sof != kSofSecureData || plen == 0 || plen > 216 || in_len != (16 + plen + 16)) return SPLC_ERR_AUTH_FAIL;
    if (sid != ctx->session_id || ctr < ctx->expected_rx_counter) return SPLC_ERR_REPLAY;
    if (*in_out_len < plen) return SPLC_ERR_INVALID_ARG;

    uint8_t nonce[12]{};
    WriteLe32(nonce + 0, sid);
    WriteLe64(nonce + 4, ctr);

    uint8_t expected_tag[16]{};
    ComputePoly1305AeadTag(ctx->rx_key, nonce, in_frame, 16, in_frame + 16, plen, expected_tag);
    bool tag_ok = FixedTimeEquals16(in_frame + 16 + plen, expected_tag);
    ::SecureZeroMemory(expected_tag, sizeof(expected_tag));
    if (!tag_ok) {
        return SPLC_ERR_AUTH_FAIL;
    }

    ChaCha20Xor(ctx->rx_key, 1, nonce, in_frame + 16, out_plain, plen);
    ctx->expected_rx_counter = ctr + 1;
    *in_out_len = plen;
    return SPLC_ERR_OK;
}

SPLC_API int32_t __cdecl splc_sec_get_session_info(
    void* handle,
    uint32_t* out_session_id,
    uint64_t* out_tx_counter,
    uint64_t* out_expected_rx_counter) {
    if (!handle) return SPLC_ERR_INVALID_ARG;
    auto* ctx = static_cast<SessionContext*>(handle);
    if (!ctx->established) return SPLC_ERR_INVALID_ARG;

    if (out_session_id) *out_session_id = ctx->session_id;
    if (out_tx_counter) *out_tx_counter = ctx->tx_counter;
    if (out_expected_rx_counter) *out_expected_rx_counter = ctx->expected_rx_counter;
    return SPLC_ERR_OK;
}

SPLC_API int32_t __cdecl splc_sec_destroy_session(void* handle) {
    if (!handle) return SPLC_ERR_OK;
    auto* ctx = static_cast<SessionContext*>(handle);
    if (ctx->ecdh_key) ::BCryptDestroyKey(ctx->ecdh_key);
    ::SecureZeroMemory(ctx, sizeof(SessionContext));
    delete ctx;
    return SPLC_ERR_OK;
}

} // extern "C"
