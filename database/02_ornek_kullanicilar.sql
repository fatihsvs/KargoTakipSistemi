-- Örnek kullanıcılar. 01_tablolar.sql çalıştırıldıktan sonra çalıştırın.
-- Şifreleri ilk girişten sonra Kullanıcılar ekranından değiştirin.
IF NOT EXISTS (SELECT 1 FROM Kullanicilar WHERE KullaniciAdi = N'admin')
    INSERT INTO Kullanicilar (KullaniciAdi, Sifre, Rol, AdSoyad, Email)
    VALUES (N'admin', N'Admin123!', N'ADMIN', N'Sistem Yöneticisi', N'admin@ornek.com');
IF NOT EXISTS (SELECT 1 FROM Kullanicilar WHERE KullaniciAdi = N'kurye1')
    INSERT INTO Kullanicilar (KullaniciAdi, Sifre, Rol, AdSoyad, Email)
    VALUES (N'kurye1', N'Kurye123!', N'KURYE', N'Örnek Kurye', N'kurye1@ornek.com');
IF NOT EXISTS (SELECT 1 FROM Kullanicilar WHERE KullaniciAdi = N'musteri1')
    INSERT INTO Kullanicilar (KullaniciAdi, Sifre, Rol, AdSoyad, Email)
    VALUES (N'musteri1', N'Musteri123!', N'MUSTERI', N'Örnek Müşteri', N'musteri1@ornek.com');